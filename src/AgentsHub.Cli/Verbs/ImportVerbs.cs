using System.CommandLine;
using System.Text.Json;
using AgentsHub.Cli.Import;
using AgentsHub.Contracts;
using AgentsHub.Formats;
using AgentsHub.Ubt.Import;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

/// <summary><c>import backlog</c> and <c>import verify</c>: load into a project, then compare the hub with the same sources.</summary>
public static class ImportVerbs
{
    private const int ExportPage = 200;
    private const int MaxShown = 50;
    private const int MaxCell = 80;

    /// <summary>A whole-file import or a full export page outlasts an ordinary call.</summary>
    private static readonly TimeSpan ImportDeadline = TimeSpan.FromMinutes(2);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Command Import(Bind bind)
    {
        return new Command("import", "Import a backlog file into a project and verify it field by field")
        {
            Backlog(bind), Verify(bind)
        };
    }

    private static Command Backlog(Bind bind)
    {
        var (file, threads, project) = Sources();
        var dryRun = new Option<bool>("--dry-run") { Description = "Validate and count, write nothing" };
        var keepChanges = new Option<bool>("--keep-changes")
        {
            Description =
                "Show the imported rows as changes in the next session capsule (default: an import is history, the capsule starts after it)"
        };
        var command = new Command("backlog",
            "Import backlog.jsonl rows (ids keep their numbers) and the open threads; any conflict writes nothing (writes at once; --dry-run writes nothing)")
        {
            file, threads, project, dryRun, keepChanges
        };
        // not queued offline: a whole file waits for the hub instead of riding the offline queue
        bind(command, false, async run =>
        {
            if (await LoadAsync(run, file, threads, project) is not { } rows)
                return Exit.Refused;
            var dry = run.Value(dryRun);
            var request = new ImportRequest
            {
                Envelope = dry ? run.ReadEnvelope() : run.WriteEnvelope(), ProjectKey = run.Value(project)!,
                DryRun = dry, KeepChanges = run.Value(keepChanges)
            };
            request.Rows.Add(rows.Select(ToWire));
            ImportReply reply;
            try
            {
                reply = await run.Hub.ImportAsync(request, run.CallWithin(ImportDeadline));
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded && !dry)
            {
                await run.Error.WriteLineAsync(
                    $"error: the hub did not answer within {ImportDeadline.TotalMinutes:0} min - the import may have been applied; check with aghub import verify");
                return Exit.CouldNotRun;
            }

            await run.PrintAsync(reply, () =>
                Toon.Fields("import",
                [
                    ("project", request.ProjectKey), ("dry_run", dry), ("created", reply.Created),
                    ("already_present", reply.AlreadyPresent)
                ])
                + Bounded("conflicts", ["conflict"], reply.Conflicts.Select(c => (IReadOnlyList<object?>)[c]).ToList(),
                    "conflicts not shown - add --json for all")
                + (reply.Conflicts.Count > 0
                    ? "result: nothing written - resolve the conflicts and import again\n"
                    : ""));
            return reply.Conflicts.Count == 0 ? Exit.Ok : Exit.Refused;
        });
        return command;
    }

    private static Command Verify(Bind bind)
    {
        var (file, threads, project) = Sources();
        var command = new Command("verify",
            "Compare the hub with the sources per external id; exit 0 only when every field and count matches")
        {
            file, threads, project
        };
        bind(command, false, async run =>
        {
            if (await LoadAsync(run, file, threads, project) is not { } rows)
                return Exit.Refused;
            var key = run.Value(project)!;
            var items = new List<ExportItem>();
            for (long after = 0; ;)
            {
                ExportReply page;
                try
                {
                    page = await run.Hub.ExportAsync(
                        new ExportRequest
                        {
                            Envelope = run.ReadEnvelope(), ProjectKey = key, AfterNumber = after, Limit = ExportPage
                        },
                        run.CallWithin(ImportDeadline));
                }
                catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
                {
                    await run.Error.WriteLineAsync(
                        $"error: the hub did not answer within {ImportDeadline.TotalMinutes:0} min");
                    return Exit.CouldNotRun;
                }

                items.AddRange(page.Items);
                if (page.Items.Count < ExportPage)
                    break;
                after = Output.NumberOf(page.Items[^1].Task.DisplayId);
            }

            var report = ImportVerifier.Compare(rows, items);
            if (run.Json)
                await run.Out.WriteLineAsync(JsonSerializer.Serialize(
                    new { passed = report.Passed, report.Counts, report.Mismatches, report.OtherTasks }, JsonOptions));
            else
                await run.Out.WriteAsync(VerifyText(key, rows.Count, items.Count - report.OtherTasks, report));
            return report.Passed ? Exit.Ok : Exit.Refused;
        });
        return command;
    }

    private static string VerifyText(string key, int source, int hub, VerifyReport report)
    {
        var cut = false;
        var text = Toon.Fields("verify",
                   [
                       ("project", key), ("passed", report.Passed), ("source", source), ("hub", hub),
                       ("other_tasks", report.OtherTasks)
                   ])
                   + Toon.Table("counts", ["status", "source", "hub"],
                       [.. report.Counts.Select(c => (IReadOnlyList<object?>)[c.Status, c.Source, c.Hub])])
                   + Bounded("mismatches", ["externalId", "field", "source", "hub"],
                       [
                           .. report.Mismatches.Select(m => (IReadOnlyList<object?>)
                               [m.ExternalId, m.Field, Cell(m.Source), Cell(m.Hub)])
                       ],
                       "mismatches not shown - add --json for all");
        return cut
            ? text + $"note: values over {MaxCell} characters are cut with … - --json prints them whole\n"
            : text;

        string? Cell(string? s)
        {
            if (s is null || s.Length <= MaxCell)
                return s;
            cut = true;
            return s[..(MaxCell - 1)] + "…";
        }
    }

    private static string Bounded(string name, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<object?>> rows,
        string more)
    {
        return Toon.Table(name, fields, [.. rows.Take(MaxShown)]) +
               (rows.Count > MaxShown ? $"more: {rows.Count - MaxShown} {more}\n" : "");
    }

    private static (Option<string> File, Option<string> Threads, Option<string> Project) Sources()
    {
        return (
            new Option<string>("--file") { Description = "The backlog.jsonl file", Required = true },
            new Option<string>("--open-threads")
            { Description = "An open-threads card whose '## Still open' paragraphs become tasks" },
            new Option<string>("--project") { Description = "Project key, e.g. DM", Required = true }
        );
    }

    /// <summary>The mapped rows; null after printing why a source is malformed.</summary>
    /// <exception cref="UsageException">A source file cannot be read.</exception>
    private static async Task<IReadOnlyList<ImportRow>?> LoadAsync(Invocation run, Option<string> file,
        Option<string> threads, Option<string> project)
    {
        try
        {
            var backlog = BacklogJsonlReader.Read(run.FullPath(run.Value(file)!));
            var open = run.Value(threads) is { } card ? OpenThreadsReader.Read(run.FullPath(card)) : [];
            return BacklogMapper.Map(backlog, open, run.Value(project)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UsageException($"cannot read a source: {ex.Message}");
        }
        catch (InvalidDataException ex)
        {
            await run.Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return null;
        }
    }

    private static ImportTask ToWire(ImportRow r)
    {
        var t = new ImportTask
        {
            Number = r.Number, ExternalSystem = r.ExternalSystem, ExternalId = r.ExternalId, Type = r.Type,
            Status = ImportVerifier.StatusText(r.Status),
            Title = r.Title
        };
        if (r.Description is not null)
            t.Description = r.Description;
        if (r.Size is { } size)
            t.Size = size.ToString();
        if (r.ClosedAt is { } closedAt)
            t.ClosedAt = closedAt.ToUnixTimeMilliseconds();
        if (r.ClosedReason is not null)
            t.ClosedReason = r.ClosedReason;
        t.Labels.Add(r.Labels);
        t.Notes.Add(r.Notes);
        t.Links.Add(r.Links.Select(l => new ImportLink { Type = l.Type, ToNumber = l.ToNumber }));
        return t;
    }
}
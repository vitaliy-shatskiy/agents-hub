using System.CommandLine;
using System.Globalization;
using AgentsHub.Contracts;
using AgentsHub.Formats;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     The <c>memory</c> verbs (D81, D92, D96). <c>merge</c>, <c>flip</c> and <c>unflip</c> are dry runs without
///     <c>--write</c>. None is queued offline: import reads the files where they are, a merge or flip is a decision of the
///     moment.
/// </summary>
public static class MemoryVerbs
{
    private const string DirOption = "--dir";
    private const string JsonFlag = " --json";
    private const string CardsKey = "cards";

    /// <summary>A run over every configured memory directory outlasts an ordinary call.</summary>
    private static readonly TimeSpan ImportDeadline = TimeSpan.FromMinutes(5);

    public static Command Memory(Bind bind)
    {
        return new Command("memory",
            "The memory cards as facts: import, verify, report, merge, roundtrip, flip, unflip, flipped, conflicts; git: the hub's own git")
        {
            MemoryImport(bind), MemoryVerify(bind), MemoryReport(bind), MemoryMerge(bind), MemoryRoundTrip(bind),
            MemoryFlip(bind, false),
            MemoryFlip(bind, true), MemoryFlipped(bind), MemoryConflicts(bind),
            MemoryGitVerb.Create(bind)
        };
    }

    private static Command MemoryRoundTrip(Bind bind)
    {
        var dir = new Option<string>(DirOption)
        {
            Description =
                "One memory directory (default: every one the scope sees: the cwd's project's and the personal ones)"
        };
        var project = new Option<string>("--project")
        {
            Description =
                "This project's directories and the personal ones (default: the cwd's project; none: personal only)"
        };
        var org = new Option<string>("--org")
        { Description = "This organisation's directories instead of a project's" };
        var command = new Command("roundtrip",
            "Render every card and index from the hub and compare with the files byte for byte (D92); exit 0 only when every file is equal and readable")
        {
            dir, project, org
        };
        bind(command, false, async run =>
        {
            var given = run.Value(dir);
            var request = new RoundTripRequest
            {
                Envelope = run.ReadEnvelope(), Directory = string.IsNullOrEmpty(given) ? "" : run.FullPath(given),
                ProjectKey = run.Value(project) ?? "",
                Org = run.Value(org) ?? ""
            };
            var reply = await run.Memory.RoundTripAsync(request, run.CallWithin(ImportDeadline));
            var next = "aghub memory roundtrip" + (request.Directory.Length > 0
                                                    ? $" --dir {Invocation.Quote(request.Directory)}"
                                                    : "")
                                                + (request.ProjectKey.Length > 0
                                                    ? $" --project {Invocation.Quote(request.ProjectKey)}"
                                                    : "")
                                                + (request.Org.Length > 0
                                                    ? $" --org {Invocation.Quote(request.Org)}"
                                                    : "") + JsonFlag;
            await run.PrintAsync(reply, () =>
                Toon.Fields("roundtrip",
                    [("directories", reply.Directories), ("files", reply.Files), ("equal", reply.Equal)])
                + Lists.Column("differences", "at", reply.Differences, next)
                + Lists.Column("unreadable", "file", reply.Unreadable, next)
                + (reply.Differences.Count + reply.Unreadable.Count == 0 && request.Directory.Length > 0
                    ? $"next: aghub memory flip --dir {Invocation.Quote(request.Directory)} --write (owner only)\n"
                    : ""));
            return reply.Differences.Count + reply.Unreadable.Count == 0 ? Exit.Ok : Exit.Refused;
        });
        return command;
    }

    private static Command MemoryFlip(Bind bind, bool unflip)
    {
        var dir = new Option<string>(DirOption) { Description = "The memory directory", Required = true };
        var command = unflip
            ? new Command("unflip",
                    "Back to the shadow phase (D92): the files are the truth again; no file is touched (owner only; a dry run without --write)")
                { dir }
            : new Command("flip",
                    "The hub becomes the source of this directory's cards (D92); refused while its round trip differs (owner only; a dry run without --write)")
                { dir };
        bind(command, false, async run =>
        {
            var request = new FlipRequest { Directory = run.FullPath(run.Value(dir)!) };
            return await run.WriteAsync(true, unflip ? "Unflip" : "Flip", request, async () =>
            {
                request.Envelope = run.WriteEnvelope();
                var reply = unflip
                    ? await run.Memory.UnflipAsync(request, run.CallWithin(ImportDeadline))
                    : await run.Memory.FlipAsync(request, run.CallWithin(ImportDeadline));
                return await run.PrintAsync(reply, () =>
                    Toon.Fields(unflip ? "unflip" : "flip",
                        [("directory", reply.Directory), ("state", reply.State), (CardsKey, reply.Cards)])
                    // files the write pass left as they were; the directory is flipped all the same
                    + (reply.NotWritten.Count == 0
                        ? ""
                        : string.Create(CultureInfo.InvariantCulture,
                              $"note: flipped; {reply.NotWritten.Count} files not written - the hub writes them on the next change or rescan\n")
                          + Lists.Column("notWritten", "file", reply.NotWritten, "the --json reply lists them all")));
            });
        });
        return command;
    }

    /// <summary>
    ///     Read only: the installer asks before removing a flip grant. Exit 3 still flipped (keep the grant), 0 proved
    ///     unflipped; anything else proves nothing.
    /// </summary>
    private static Command MemoryFlipped(Bind bind)
    {
        var dir = new Option<string>(DirOption)
        { Description = "One memory directory, by its path or its real path (default: every one the hub holds)" };
        var command = new Command("flipped",
                "Which memory directories are flipped (D92); exit 3 when a listed directory is flipped, 0 when none is (read only; every directory: owner only)")
            { dir };
        bind(command, false, async run =>
        {
            var given = run.Value(dir);
            var request = new FlipRequest
            { Envelope = run.ReadEnvelope(), Directory = string.IsNullOrEmpty(given) ? "" : run.FullPath(given) };
            var reply = await run.Memory.FlipStateAsync(request, run.Call);
            var next = "aghub memory flipped" +
                       (request.Directory.Length > 0 ? $" --dir {Invocation.Quote(request.Directory)}" : "") +
                       JsonFlag;
            await run.PrintAsync(reply, () => Lists.Bounded("directories", ["directory", "state", CardsKey],
                [.. reply.Directories.Select(d => (IReadOnlyList<object?>)[d.Directory, d.State, d.Cards])], next));
            return reply.Directories.Any(d => string.Equals(d.State, "flipped", StringComparison.Ordinal)) ? Exit.Flipped : Exit.Ok;
        });
        return command;
    }

    private static Command MemoryConflicts(Bind bind)
    {
        var dir = new Option<string>(DirOption) { Description = "One memory directory (default: every one)" };
        var project = new Option<string>("--project")
        { Description = "This project's conflicts (default: the cwd's project; none: personal ones only)" };
        var org = new Option<string>("--org") { Description = "This organisation's conflicts instead of a project's" };
        var command = new Command("conflicts",
                "Hub edits that a file edit overrode (the file won), and content a card write kept beside a card: for review")
            { dir, project, org };
        bind(command, false, async run =>
        {
            var given = run.Value(dir);
            var request = new MemoryConflictsRequest
            {
                Envelope = run.ReadEnvelope(), Directory = string.IsNullOrEmpty(given) ? "" : run.FullPath(given),
                ProjectKey = run.Value(project) ?? "",
                Org = run.Value(org) ?? ""
            };
            var reply = await run.Memory.MemoryConflictsAsync(request, run.Call);
            var next = "aghub memory conflicts" + (request.Directory.Length > 0
                                                    ? $" --dir {Invocation.Quote(request.Directory)}"
                                                    : "")
                                                + (request.ProjectKey.Length > 0
                                                    ? $" --project {Invocation.Quote(request.ProjectKey)}"
                                                    : "")
                                                + (request.Org.Length > 0
                                                    ? $" --org {Invocation.Quote(request.Org)}"
                                                    : "") + JsonFlag;
            return await run.PrintAsync(reply, () => Lists.Bounded("conflicts",
                ["card", "hub_fact", "file_fact", "hub_text", "file_text", "org", "notice"],
                [
                    .. reply.Conflicts.Select(c => (IReadOnlyList<object?>)
                        [c.Card, c.HubFact, c.FileFact, c.HubText, c.FileText, c.Org, c.Notice])
                ], next));
        });
        return command;
    }

    private static Command MemoryImport(Bind bind)
    {
        var dryRun = new Option<bool>("--dry-run") { Description = "Read, cut and report; write nothing" };
        var roots = Roots();
        var command = new Command("import",
                "Import the configured memory directories into facts (never writes a card file; writes at once; --dry-run writes nothing)")
            { dryRun, roots };
        bind(command, false, async run =>
        {
            var dry = run.Value(dryRun);
            var request = new MemoryImportRequest
            { Envelope = dry ? run.ReadEnvelope() : run.WriteEnvelope(), DryRun = dry };
            request.Roots.Add((run.Value(roots) ?? []).Select(run.FullPath));
            MemoryImportReply reply;
            try
            {
                reply = await run.Memory.MemoryImportAsync(request, run.CallWithin(ImportDeadline));
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded && !dry)
            {
                await run.Error.WriteLineAsync(
                    $"error: the hub did not answer within {ImportDeadline.TotalMinutes:0} min - the import may have been applied; it is idempotent: run it again, then aghub memory verify");
                return Exit.CouldNotRun;
            }

            return await run.PrintAsync(reply,
                () => Report("import", reply,
                    $"aghub memory import{(dry ? " --dry-run" : "")}{RootFlags(run, roots)} --json"));
        });
        return command;
    }

    private static Command MemoryVerify(Bind bind)
    {
        var roots = Roots();
        var command = new Command("verify",
            "Compare the hub with the card files; exit 0 only when every card is in the hub, unchanged and rendered byte for byte")
        {
            roots
        };
        bind(command, false, async run =>
        {
            var request = new MemoryImportRequest { Envelope = run.ReadEnvelope() };
            request.Roots.Add((run.Value(roots) ?? []).Select(run.FullPath));
            var reply = await run.Memory.MemoryVerifyAsync(request, run.CallWithin(ImportDeadline));
            await run.PrintAsync(reply,
                () => Report("verify", reply, $"aghub memory verify{RootFlags(run, roots)} --json"));
            return reply.CoverageFailures.Count + reply.RoundTripFailures.Count + reply.Unreadable.Count +
                reply.GoneCards.Count == 0
                    ? Exit.Ok
                    : Exit.Refused;
        });
        return command;
    }

    private static Command MemoryReport(Bind bind)
    {
        var project = new Option<string>("--project")
        {
            Description =
                "Similar pairs of this project's facts (default: the cwd's project; none: personal facts only)"
        };
        var org = new Option<string>("--org")
        { Description = "Similar pairs of this organisation's facts instead of a project's" };
        var command = new Command("report",
                "A dry-run import's lists and the similar-fact pairs the owner may merge (D96); owner only")
            { project, org };
        bind(command, false, async run =>
        {
            var request = new MemoryReportRequest
            { Envelope = run.ReadEnvelope(), ProjectKey = run.Value(project) ?? "", Org = run.Value(org) ?? "" };
            var reply = await run.Memory.MemoryReportAsync(request, run.CallWithin(ImportDeadline));
            return await run.PrintAsync(reply, () =>
            {
                var next = "aghub memory report" + (request.ProjectKey.Length > 0
                                                     ? $" --project {Invocation.Quote(request.ProjectKey)}"
                                                     : "")
                                                 + (request.Org.Length > 0
                                                     ? $" --org {Invocation.Quote(request.Org)}"
                                                     : "") + JsonFlag;
                var text = Report("import", reply.Import, next)
                           + Lists.Bounded("similar", ["a", "b", "score"],
                           [
                               .. reply.Similar.Select(s => (IReadOnlyList<object?>)
                                   [s.FactA, s.FactB, Math.Round(s.Score, 3)])
                           ], next);
                return text + (reply.VectorsUsed
                    ? "next: check a pair with aghub fact show, then aghub memory merge <F> <F> --write (owner only)\n"
                    : "note: no fact vectors exist yet, so no similar pairs were computed - the list is empty, not \"none similar\"\n");
            });
        });
        return command;
    }

    private static Command MemoryMerge(Bind bind)
    {
        var facts = new Argument<string[]>("facts")
        {
            Description = "Two facts, e.g. F-12 F-40: the older id is kept, the other retired into it",
            Arity = new ArgumentArity(2, 2)
        };
        var command = new Command("merge",
                "Merge two similar facts the owner checked (owner only, D96); each card keeps its wording; a dry run without --write")
            { facts };
        bind(command, false, async run =>
        {
            var pair = run.Value(facts)!;
            var request = new FactMergeRequest { Keep = pair[0], Drop = pair[1] };
            return await run.WriteAsync(true, "FactMerge", request, async () =>
            {
                request.Envelope = run.WriteEnvelope();
                var reply = await run.Memory.FactMergeAsync(request, run.Call);
                var dropped = pair.Select(p => p.StartsWith("f-", StringComparison.Ordinal) ? "F-" + p[2..] : p)
                    .FirstOrDefault(p => !string.Equals(p, reply.Kept.DisplayId, StringComparison.Ordinal)) ?? pair[1];
                return await run.PrintAsync(reply, () => $"merged: {dropped} into {reply.Kept.DisplayId}\n");
            });
        });
        return command;
    }

    private static string Report(string name, MemoryImportReply r, string next)
    {
        return Toon.Fields(name,
               [
                   ("dry_run", r.DryRun), ("directories", r.Directories),
                   ("directories_without_index", r.DirectoriesWithoutIndex), (CardsKey, r.Cards),
                   ("seen_through_junctions", r.SeenThroughJunctions), ("archived_cards", r.ArchivedCards),
                   ("facts", r.Facts), ("facts_closed", r.FactsClosed),
                   ("batches", r.Batches)
               ])
               + Toon.Table("cards_per_org", ["org", CardsKey],
               [
                   .. r.CardsPerOrg.OrderBy(o => o.Key, StringComparer.Ordinal)
                       .Select(o => (IReadOnlyList<object?>)[o.Key, o.Value])
               ])
               + Lists.Column("coverage_failures", "card_lines", r.CoverageFailures, next)
               + Lists.Column("unreadable", "card", r.Unreadable, next)
               + Lists.Column("round_trip_failures", "card", r.RoundTripFailures, next)
               + Lists.Column("dangling", "link", r.Dangling, next)
               + Lists.Column("ambiguous", "link", r.Ambiguous, next)
               + Lists.Column("merged", "facts", r.Merged, next)
               + (r.UnindexedNotComputed
                   ? Toon.Line("unindexed", "not computed: partial run") + "\n"
                   : Lists.Column("unindexed", "card", r.Unindexed, next))
               + Lists.Column("long_facts", "at", r.LongFacts, next)
               + Lists.Column("untyped_cards", "card", r.UntypedCards, next)
               + Lists.Column("gone_cards", "card", r.GoneCards, next)
               + Lists.Column("work_term_timeouts", "card", r.WorkTermTimeouts, next)
               + Lists.Column("parse_timeouts", "card", r.ParseTimeouts, next)
               + Lists.Column("archive_conflicts", "card", r.ArchiveConflicts, next)
               + Lists.Column("orgs_held", "card", r.OrgsHeld, next)
               + Lists.Column("conflicts", "conflict", r.Conflicts, next)
               + Lists.Column("now_indexes", "card", r.NowIndexes, next);
    }

    private static Option<string[]> Roots()
    {
        return new Option<string[]>("--root")
        { Description = "Only this configured memory directory; repeat for more (default: every one)" };
    }

    private static string RootFlags(Invocation run, Option<string[]> roots)
    {
        return string.Concat((run.Value(roots) ?? []).Select(r => " --root " + Invocation.Quote(run.FullPath(r))));
    }
}
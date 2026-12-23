using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.Cli.Perf;
using AgentsHub.Contracts;
using AgentsHub.Formats;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>perf</c>: the hook journal per verb (p50/p95 wall ms, 300 ms misses, runs) by machine load, and the gate's
///     flaky-test journal. Local files only; a missing journal prints "no data", never a zero.
/// </summary>
public static class PerfVerbs
{
    private const string NoData = "no data";

    /// <summary>The hook journal is read no further back (<see cref="HookRunJournal.LookBack" />).</summary>
    private const int MaxDays = 35;

    public static Command Perf(Bind bind)
    {
        var days = new Option<int>("--days")
        {
            Description = $"Only rows of the last N days, 1 to {MaxDays}; 0 = all {MaxDays} the hook journal is read for",
            DefaultValueFactory = _ => 7
        };
        var command = new Command("perf",
            "Hook speed per verb from the live journal (p50/p95, 300 ms misses, low vs high load) and the gate's flaky tests")
        {
            days
        };
        bind(command, false, run => RunAsync(run, run.Value(days)));
        return command;
    }

    private static async Task<int> RunAsync(Invocation run, int window)
    {
        if (window is < 0 or > MaxDays)
            throw new UsageException($"--days takes 0 to {MaxDays}");
        if (run.Env("LOCALAPPDATA") is not { Length: > 0 } local)
        {
            await run.Error.WriteLineAsync("error: LOCALAPPDATA is not set: the journals live under it")
                .ConfigureAwait(false);
            return Exit.CouldNotRun;
        }

        var now = TimeProvider.System.GetUtcNow();
        var since = now.AddDays(-(window == 0 ? MaxDays : window));
        HookRunRead? hooks;
        IReadOnlyList<string>? gateLines;
        try
        {
            hooks = HookRunJournal.ReadRecent(HookRunJournal.PathUnder(local), since, now);
            gateLines = HookRunJournal.ReadLines(Path.Combine(local, GateJournal.Directory, GateJournal.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await run.Error.WriteLineAsync($"error: a journal cannot be read: {ex.Message}").ConfigureAwait(false);
            return Exit.CouldNotRun;
        }

        var summary = hooks is null
            ? null
            : HookRunStats.ByVerbAndLoad(hooks.Runs.Where(r => r.At >= since.UtcDateTime));
        var malformed = hooks?.Malformed ?? 0;
        var gate = gateLines is null ? null : GateJournal.Read(gateLines, since);
        await run.Out.WriteAsync(run.Json ? Json(summary, malformed, gate) : Text(summary, malformed, gate))
            .ConfigureAwait(false);
        return Exit.Ok;
    }

    private static string Text(IReadOnlyList<HookRunSummary>? hooks, int malformed, GateRead? gate)
    {
        var s = new StringBuilder();
        if (hooks is null)
            s.Append(Toon.Line("hooks", NoData)).Append('\n');
        else
            s.Append(Toon.Table("hooks", ["verb", "load", "runs", "p50", "p95", "miss300"],
                [.. hooks.Select(h => (IReadOnlyList<object?>)[h.Verb, h.Load, h.Count, h.P50, h.P95, h.Misses])]));
        if (malformed > 0)
            s.Append(Toon.Line("hooksMalformed", malformed)).Append('\n');
        if (gate is not { } g)
            return s.Append(Toon.Line("flaky", NoData)).Append('\n').ToString();
        s.Append(Toon.Table("flaky", ["name", "kind", "count", "maxSeconds", "last"],
            [.. g.Flakes.Select(f => (IReadOnlyList<object?>)[f.Name, f.Kind, f.Count, f.MaxSeconds, f.Last])]));
        if (g.Malformed > 0)
            s.Append(Toon.Line("flakyMalformed", g.Malformed)).Append('\n');
        if (g.UnknownKinds > 0)
            s.Append(Toon.Line("flakyUnknownKinds", g.UnknownKinds)).Append('\n');
        return s.ToString();
    }

    private static string Json(IReadOnlyList<HookRunSummary>? hooks, int malformed, GateRead? gate)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WritePropertyName("hooks");
            if (hooks is null)
                w.WriteNullValue();
            else
                WriteHooks(w, hooks);
            w.WriteNumber("hooksMalformed", malformed);
            w.WritePropertyName("flaky");
            if (gate is not { } g)
                w.WriteNullValue();
            else
                WriteFlakes(w, g.Flakes);
            w.WriteNumber("flakyMalformed", gate?.Malformed ?? 0);
            w.WriteNumber("flakyUnknownKinds", gate?.UnknownKinds ?? 0);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    private static void WriteHooks(Utf8JsonWriter w, IReadOnlyList<HookRunSummary> hooks)
    {
        w.WriteStartArray();
        foreach (var h in hooks)
        {
            w.WriteStartObject();
            w.WriteString("verb", h.Verb);
            w.WriteString("load", h.Load);
            w.WriteNumber("runs", h.Count);
            w.WriteNumber("p50", h.P50);
            w.WriteNumber("p95", h.P95);
            w.WriteNumber("miss300", h.Misses);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    private static void WriteFlakes(Utf8JsonWriter w, IReadOnlyList<GateFlake> flakes)
    {
        w.WriteStartArray();
        foreach (var f in flakes)
        {
            w.WriteStartObject();
            w.WriteString("name", f.Name);
            w.WriteString("kind", f.Kind);
            w.WriteNumber("count", f.Count);
            if (f.MaxSeconds is { } max)
                w.WriteNumber("maxSeconds", max);
            else
                w.WriteNull("maxSeconds");
            if (f.Last is { } last)
                w.WriteString("last", last.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            else
                w.WriteNull("last");
            if (f.Log is { } log)
                w.WriteString("log", log);
            else
                w.WriteNull("log");
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }
}

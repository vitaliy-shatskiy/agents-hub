using System.CommandLine;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.Contracts;
using AgentsHub.Formats;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>atlas views</c> and <c>atlas view &lt;view&gt;</c>: what the site's Atlas shows, for agents. The hub answers the
///     site's reads with the same code and scope rules; Node derives the view with the site's own functions from
///     <see cref="BundleName" />, shipped beside aghub.exe.
/// </summary>
public static class AtlasViewVerbs
{
    public const string BundleName = "atlas-view.mjs";

    /// <summary>Overrides the bundle's path (a development build: web/packages/atlas-cli/dist/atlas-view.mjs).</summary>
    public const string BundleEnv = "AGHUB_ATLAS_VIEW";

    /// <summary>Overrides the Node executable (else <c>node</c> on PATH).</summary>
    public const string NodeEnv = "AGHUB_NODE";

    private const int MaxLimit = 2000;

    private const string SourcePathKey = "sourcePath";

    /// <summary>Bound for rendering the hub's largest set (2,000 nodes, 6,000 edges).</summary>
    public static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(60);

    /// <summary>A view's set may be large, so the read gets longer than an ordinary call.</summary>
    private static readonly TimeSpan ReadDeadline = TimeSpan.FromSeconds(30);

    /// <summary>The site's view ids (web/packages/core atlas/views.ts <c>atlasViewIds</c>).</summary>
    public static readonly string[] Views =
        ["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"];

    /// <summary><c>atlas views</c>: the views with their counts, generation time and staleness.</summary>
    public static Command ViewsCommand(Bind bind)
    {
        var scope = new ScopeOptions();
        var command = new Command("views",
            "The Atlas home: the eight views with their counts, when generated, whether stale; the newest generation the scope sees");
        scope.AddTo(command);
        bind(command, false, async run =>
        {
            var reply = await run.Memory.AtlasHomeAsync(
                new AtlasHomeRequest { Envelope = run.ReadEnvelope(), Scope = scope.Args(run) },
                run.CallWithin(ReadDeadline));
            return await run.PrintAsync(reply, () => HomeText(reply, scope.Line(run)));
        });
        return command;
    }

    private static string Instant(long unixMs)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).UtcDateTime
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    private static string Iso(long unixMs)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).UtcDateTime
            .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    private static string HomeText(AtlasHomeReply reply, string scopeLine)
    {
        var s = new StringBuilder();
        s.Append(Toon.Line("scope", reply.Scope)).Append('\n');
        var g = reply.Generation;
        s.Append(Toon.Line("generation", g is null ? null : $"{g.Id} at {Instant(g.AtUnixMs)} by {g.By}")).Append('\n');
        if (g is null)
            s.Append(
                "note: no Atlas generation yet in this scope (aghub atlas push --config <file> --write, or aghub atlas refresh); the counts below are of what the hub holds now\n");
        else if (!g.Counted)
            s.Append("note: the generation touched this scope without counting for it: its changes are no numbers\n");
        else
            s.Append(Toon.Line("changes",
                    $"{g.Slots} slots, {g.Added} added, {g.Removed} removed, {g.Dropped} dropped, {g.AttrsChanged} attribute rows changed, {g.Problems} problems"))
                .Append('\n');
        s.Append(Toon.Table("views", ["view", "counts", "capped", "generatedAt", "stale"], [
            .. reply.Views.Select(v => (IReadOnlyList<object?>)
            [
                v.View,
                string.Join(" · ",
                    v.Units.Select(u =>
                        $"{Invocation.Number(u.Count)}{(v.Capped && string.Equals(u.Unit, "nodes", StringComparison.Ordinal) ? "+" : "")} {u.Unit}")),
                v.Capped,
                v.GeneratedAtUnixMs == 0 ? null : Instant(v.GeneratedAtUnixMs), v.Stale.Length == 0 ? null : v.Stale
            ])
        ]));
        s.Append($"next: aghub atlas view <view>{scopeLine} (views: {string.Join(", ", Views)})\n");
        return s.ToString();
    }

    public static Command ViewCommand(Bind bind)
    {
        var scope = new ScopeOptions();
        var view = new Argument<string>("view") { Description = string.Join(", ", Views) };
        view.AcceptOnlyFromAmong(Views);
        var path = new Argument<string[]>("path")
        {
            Description =
                "The site's path after the view: project <key> [context|container|component <container> [<module> [<component>]]|code ...]; data-model <module>; dynamic <scenario>; matrix projects|packages",
            Arity = ArgumentArity.ZeroOrMore
        };
        var asOf = new Option<string>("--asof")
        {
            Description =
                "The site's ?asof=: the Atlas as it was at an instant (ISO 8601 with an offset, e.g. 2026-10-11T19:00:00Z)"
        };
        var limit = new Option<int>("--limit")
        { Description = $"Rows per table, 1 to {MaxLimit} (default 50)", DefaultValueFactory = _ => 50 };
        limit.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > MaxLimit))
                r.AddError($"--limit must be 1 to {MaxLimit}, not {n}");
        });
        // the site's address keys (web/packages/core atlas/url.ts)
        (Option<string[]> Option, string Key)[] lists =
        [
            (new Option<string[]>("--hide") { Description = "The site's ?hide=: node kinds not drawn (comma list or repeated)" },
                "hide"),
            (new Option<string[]>("--hide-edges") { Description = "The site's ?hideEdges=: edge kinds not drawn" },
                "hideEdges"),
            (new Option<string[]>("--hide-states") { Description = "The site's ?hideStates=: decision states not drawn (decisions)" },
                "hideStates"),
            (new Option<string[]>("--effects") { Description = "The site's ?effects=: hook effects - x keeps only x, -x hides x (write --effects=-x) (hooks)" },
                "effects"),
            (new Option<string[]>("--impl") { Description = "The site's ?impl=: hook implementations, as --effects (hooks)" },
                "impl")
        ];
        (Option<string> Option, string Key)[] values =
        [
            (new Option<string>("--node", "--table", "--hook") { Description = "The site's ?node= (?table=, ?hook=): the selected node - its rows and edges" },
                "node"),
            (new Option<string>("--only") { Description = "The site's ?only=: a chip (decisions: uncited, cites-superseded; deployment: mismatch, observed-only, declared-only; matrix: cycles, conflicts)" },
                "only"),
            (new Option<string>("--row") { Description = "The site's ?row=: a matrix row's id (with --col: one cell)" },
                "row"),
            (new Option<string>("--col") { Description = "The site's ?col=: a matrix column's id" }, "col"),
            (new Option<string>("--step") { Description = "The site's ?step=: a scenario's step by its place (dynamic)" },
                "step"),
            (new Option<string>("--steps") { Description = "The site's ?steps=: how many steps of the scenario are shown (default 20)" },
                "steps")
        ];
        var command = new Command("view",
            "One Atlas view as the site derives it: TOON tables (counts first) and one Mermaid diagram; the site's address parameters as options")
        {
            view, path, asOf, limit
        };
        foreach (var (o, _) in lists)
            command.Options.Add(o);
        foreach (var (o, _) in values)
            command.Options.Add(o);
        scope.AddTo(command);
        bind(command, false, async run =>
        {
            var name = run.Value(view)!;
            var segments = run.Value(path) ?? [];
            var request = new AtlasViewRequest { Envelope = run.ReadEnvelope(), View = name, Scope = scope.Args(run) };
            if (run.Value(asOf) is { Length: > 0 } instant)
                request.AsOfUnixMs = AsOfUnixMs(instant);
            var query = Query(run, lists, values);
            var reply = await run.Memory.AtlasViewAsync(request, run.CallWithin(ReadDeadline));
            if (run.Json)
                return await run.PrintAsync(reply, () => "");
            var options = Options(run, lists, values, run.Value(asOf));
            var input = Input(reply,
                "/atlas/" + string.Join('/', new[] { name }.Concat(segments.Select(Uri.EscapeDataString))),
                query.Count == 0 ? "" : "?" + string.Join('&', query), run.Value(limit),
                $"aghub atlas view {name} {{path}}{options}{scope.Line(run)}");
            return await RenderAsync(run, input);
        });
        return command;
    }

    /// <summary><c>--asof</c> as the site's address takes it: an instant with seconds and an explicit offset.</summary>
    private static long AsOfUnixMs(string instant)
    {
        if (!DateTimeOffset.TryParseExact(instant, ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var at) || !(instant.EndsWith('Z') || instant[^6] is '+' or '-'))
            throw new UsageException(
                $"--asof {instant}: give an instant with seconds and an offset, as the site's address (2026-10-11T19:00:00Z)");
        return at.ToUnixTimeMilliseconds();
    }

    private static List<string> Query(Invocation run, (Option<string[]> Option, string Key)[] lists,
        (Option<string> Option, string Key)[] values)
    {
        var query = new List<string>();
        foreach (var (o, key) in lists)
            if (run.Value(o) is { Length: > 0 } items)
                query.Add(
                    $"{key}={string.Join(',', items.SelectMany(i => i.Split(',')).Where(i => i.Length > 0).Select(EncodeItem))}");
        foreach (var (o, key) in values)
            if (run.Value(o) is { Length: > 0 } v)
                query.Add($"{key}={Uri.EscapeDataString(v)}");
        return query;
    }

    private static StringBuilder Options(Invocation run, (Option<string[]> Option, string Key)[] lists,
        (Option<string> Option, string Key)[] values, string? asOf)
    {
        var options = new StringBuilder();
        foreach (var (o, _) in lists)
            if (run.Value(o) is { Length: > 0 } items)
                options.Append(' ').Append(o.Name).Append('=').Append(Invocation.Quote(string.Join(',', items)));
        foreach (var (o, _) in values)
            if (run.Value(o) is { Length: > 0 } v)
                options.Append(' ').Append(o.Name).Append(' ').Append(Invocation.Quote(v));
        if (asOf is { Length: > 0 })
            options.Append(" --asof ").Append(asOf);
        return options;
    }

    /// <summary>A list item as url.ts encodes it: percent-encoded on its own; a leading "-" (sign) stays bare.</summary>
    private static string EncodeItem(string item)
    {
        return item.StartsWith('-') ? "-" + Uri.EscapeDataString(item[1..]) : Uri.EscapeDataString(item);
    }

    /// <summary>The bundle's input (<c>ViewInput</c>): the raw set as the site's <c>setOf</c> builds it.</summary>
    internal static byte[] Input(AtlasViewReply reply, string path, string search, int limit, string command)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("path", path);
            w.WriteString("search", search);
            w.WriteString("scope", reply.Scope);
            w.WriteNumber("limit", limit);
            w.WriteString("command", command);
            WriteGeneration(w, reply.Generation);
            w.WriteStartObject("set");
            w.WriteStartArray("nodes");
            foreach (var n in reply.Nodes)
                WriteNode(w, n);
            w.WriteEndArray();
            w.WriteStartArray("edges");
            foreach (var e in reply.Edges)
                WriteEdge(w, e);
            w.WriteEndArray();
            w.WriteStartObject("server");
            w.WriteBoolean("nodesCapped", reply.NodesCapped);
            w.WriteBoolean("edgesCapped", reply.EdgesCapped);
            w.WriteNumber("edgesTotal", reply.EdgesTotal);
            w.WriteEndObject();
            WriteGeneration(w, reply.Generation);
            if (reply.HasAsOfUnixMs)
                w.WriteString("asOf", Iso(reply.AsOfUnixMs));
            else
                w.WriteNull("asOf");
            w.WriteBoolean("attrsCapped", reply.AttrsCapped);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static void WriteNode(Utf8JsonWriter w, AtlasViewNode n)
    {
        w.WriteStartObject();
        w.WriteString("ref", n.Ref);
        w.WriteString("kind", n.Kind);
        w.WriteString("key", n.Key);
        w.WriteString("label", n.Label);
        w.WriteBoolean("work", n.Work);
        w.WriteBoolean("unresolved", n.Unresolved);
        w.WriteStartArray("attrs");
        foreach (var a in n.Attrs)
        {
            w.WriteStartObject();
            w.WriteString("origin", a.Origin);
            w.WriteString(SourcePathKey, a.SourcePath);
            WriteLine(w, a.HasLine, a.Line);
            w.WriteString("json", a.Json);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        WriteStringOrNull(w, SourcePathKey, n.HasSourcePath, n.SourcePath);
        WriteLine(w, n.HasLine, n.Line);
        w.WriteStartArray("projectKeys");
        foreach (var k in n.ProjectKeys)
            w.WriteStringValue(k);
        w.WriteEndArray();
        if (n.SourceChangedPath.Length > 0)
        {
            w.WriteStartObject("sourceChanged");
            w.WriteString("path", n.SourceChangedPath);
            w.WriteString("at", Iso(n.SourceChangedAtUnixMs));
            w.WriteEndObject();
        }
        else
        {
            w.WriteNull("sourceChanged");
        }

        WriteStringOrNull(w, "offSwitch", n.HasOffSwitch, n.OffSwitch);
        w.WriteEndObject();
    }

    private static void WriteEdge(Utf8JsonWriter w, AtlasViewEdge e)
    {
        w.WriteStartObject();
        w.WriteString("id", e.Id);
        w.WriteString("from", e.From);
        w.WriteString("to", e.To);
        w.WriteString("kind", e.Kind);
        w.WriteString("origin", e.Origin);
        WriteStringOrNull(w, SourcePathKey, e.HasSourcePath, e.SourcePath);
        WriteLine(w, e.HasLine, e.Line);
        WriteStringOrNull(w, "attrs", e.HasAttrs, e.Attrs);
        w.WriteBoolean("work", e.Work);
        w.WriteEndObject();
    }

    private static void WriteStringOrNull(Utf8JsonWriter w, string name, bool has, string value)
    {
        if (has)
            w.WriteString(name, value);
        else
            w.WriteNull(name);
    }

    private static void WriteLine(Utf8JsonWriter w, bool has, int line)
    {
        if (has)
            w.WriteNumber("line", line);
        else
            w.WriteNull("line");
    }

    private static void WriteGeneration(Utf8JsonWriter w, AtlasGenerationInfo? g)
    {
        if (g is null)
        {
            w.WriteNull("generation");
            return;
        }

        w.WriteStartObject("generation");
        w.WriteString("id", Invocation.Number(g.Id));
        w.WriteString("at", Iso(g.AtUnixMs));
        w.WriteEndObject();
    }

    /// <summary>Runs the bundle with Node; a missing Node or bundle, a timeout or a failed render exits 2.</summary>
    private static async Task<int> RenderAsync(Invocation run, byte[] input)
    {
        var bundle = run.Env(BundleEnv) is { Length: > 0 } given
            ? Path.GetFullPath(given, run.Cwd)
            : Path.Combine(AppContext.BaseDirectory, BundleName);
        if (!File.Exists(bundle))
        {
            await run.Error.WriteLineAsync(
                $"error: the Atlas view bundle {bundle} is missing: aghub install ships it beside aghub.exe (a development build: "
                + $"pnpm --dir web build, then set {BundleEnv} to web/packages/atlas-cli/dist/{BundleName}); --json prints the hub's set without it");
            return Exit.CouldNotRun;
        }

        var node = run.Env(NodeEnv) is { Length: > 0 } n ? n : "node";
        var info = new ProcessStartInfo(node)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add(bundle);
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"{node} did not start");
        }
        catch (Win32Exception ex)
        {
            await run.Error.WriteLineAsync(
                $"error: Node could not be started ({node}: {ex.Message}): the Atlas views are derived by the site's code under Node 24 - "
                + $"put node on PATH or set {NodeEnv}; --json prints the hub's set without it");
            return Exit.CouldNotRun;
        }

        using (process)
        {
            using var timeout = new CancellationTokenSource(RenderTimeout);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(input, timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                var (text, errors) = (await stdout, await stderr);
                if (process.ExitCode != 0)
                {
                    await run.Error.WriteLineAsync(
                        $"error: the Atlas view bundle exited {Invocation.Number(process.ExitCode)}: {errors.Trim()}");
                    return Exit.CouldNotRun;
                }

                await run.Out.WriteAsync(text);
                return Exit.Ok;
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                process.Kill(true);
                await run.Error.WriteLineAsync(
                    $"error: the Atlas view bundle did not finish within {RenderTimeout.TotalSeconds:0} s; narrow the view (--hide, a path) or use --json");
                return Exit.CouldNotRun;
            }
            catch (IOException ex)
            {
                await run.Error.WriteLineAsync(
                    $"error: the Atlas view bundle could not be fed its input ({ex.Message}): {(await stderr).Trim()}");
                return Exit.CouldNotRun;
            }
        }
    }

    private sealed class ScopeOptions
    {
        public Option<string> Project { get; } = new("--project")
        { Description = "The site's ?project=: a hub project key (default: the cwd's project)" };

        public Option<string> Org { get; } = new("--org")
        { Description = "The site's ?org=: ALL, PERSONAL, WORK or an organisation's name" };

        public Option<bool> AllProjects { get; } = new("--all-projects")
        { Description = "The site's All projects (the personal organisations), not the cwd's project" };

        public void AddTo(Command c)
        {
            c.Options.Add(Project);
            c.Options.Add(Org);
            c.Options.Add(AllProjects);
        }

        public AtlasScopeArgs Args(Invocation run)
        {
            return new AtlasScopeArgs
            {
                Project = run.Value(Project) ?? "", Org = run.Value(Org) ?? "", AllProjects = run.Value(AllProjects)
            };
        }

        public string Line(Invocation run)
        {
            return (run.Value(Project) is { Length: > 0 } p ? $" --project {Invocation.Quote(p)}" : "") +
                   (run.Value(Org) is { Length: > 0 } o ? $" --org {Invocation.Quote(o)}" : "")
                   + (run.Value(AllProjects) ? " --all-projects" : "") + run.Scope;
        }
    }
}
using System.CommandLine;
using System.CommandLine.Parsing;
using AgentsHub.Cli.Queue;
using AgentsHub.Cli.Verbs;
using AgentsHub.Cli.Verbs.Installer;
using Grpc.Core;

namespace AgentsHub.Cli;

/// <summary>The <c>aghub</c> command line (D81): parse, run one verb, map the outcome to an exit code.</summary>
public static class Aghub
{
    public static Task<int> RunAsync(string[] args, CliHost host, CancellationToken ct = default)
    {
        return RunAsync(args, host, InstallHost.ThisPc, ct);
    }

    /// <summary>The run with the install verbs on <paramref name="install" />: a test's elevation and machine, else this PC's.</summary>
    public static async Task<int> RunAsync(string[] args, CliHost host, InstallHost install, CancellationToken ct = default)
    {
        var globals = new GlobalOptions();
        var root = Build(host, globals, install);
        // no response files: an argument starting with @ is text
        var parse = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        var taken = MistypedOptions(parse);
        if (parse.Errors.Count > 0 || taken.Count > 0)
        {
            // a refusal is written whole: a cancelled run still ends with its exit code
            foreach (var e in parse.Errors)
                await host.Error.WriteLineAsync($"error: {e.Message}", CancellationToken.None).ConfigureAwait(false);
            foreach (var t in taken)
                await host.Error.WriteLineAsync($"error: Unrecognized command or argument '{t}'.", CancellationToken.None)
                    .ConfigureAwait(false);
            foreach (var hint in Hints(parse, taken))
                await host.Error.WriteLineAsync(hint, CancellationToken.None).ConfigureAwait(false);
            await host.Error.WriteLineAsync("usage: aghub <verb> [options]; aghub <verb> --help lists them", CancellationToken.None)
                .ConfigureAwait(false);
            return Exit.CouldNotRun;
        }

        return await parse
            .InvokeAsync(
                new InvocationConfiguration
                { Output = host.Out, Error = host.Error, EnableDefaultExceptionHandler = false }, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Words starting with <c>--</c> that a positional argument swallowed before any <c>--</c> separator: the parser
    ///     hands a mistyped option to such an argument, and the verb would then run.
    /// </summary>
    private static List<string> MistypedOptions(ParseResult parse)
    {
        var separator = parse.Tokens.ToList().FindIndex(t => t.Type == TokenType.DoubleDash);
        var literal = separator < 0
            ? []
            : parse.Tokens.Skip(separator + 1).ToHashSet(ReferenceEqualityComparer.Instance);
        return
        [
            .. parse.CommandResult.Children.OfType<ArgumentResult>().SelectMany(a => a.Tokens)
                .Where(t => t.Value.StartsWith("--", StringComparison.Ordinal) && !literal.Contains(t))
                .Select(t => t.Value)
        ];
    }

    /// <summary>
    ///     Per unknown word the closest verb or option of its command, else the list the command takes. A word after a verb
    ///     without subcommands is an extra argument and gets no hint.
    /// </summary>
    private static IEnumerable<string> Hints(ParseResult parse, IReadOnlyList<string> taken)
    {
        var command = parse.CommandResult.Command;
        var tokens = parse.UnmatchedTokens.Concat(taken).Distinct(StringComparer.Ordinal);
        // an unknown verb: the words after it belong to it, only the verb gets a hint
        if (parse.CommandResult.Parent is null)
            tokens = tokens.Take(1);
        var hints = new List<string>();
        foreach (var token in tokens)
        {
            var option = token.StartsWith('-');
            if (!option && command.Subcommands.Count == 0)
                continue;
            var names = (option
                    ? OptionNames(parse.CommandResult)
                    : command.Subcommands.Where(c => !c.Hidden).Select(c => c.Name))
                .Distinct(StringComparer.Ordinal).ToList();
            var closest = names.Select(n => (Name: n, Distance: Distance(token, n))).OrderBy(c => c.Distance)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .FirstOrDefault();
            hints.Add(closest.Name is not null && closest.Distance <= Math.Max(1, token.Length / 3)
                ? $"'{token}': did you mean '{closest.Name}'?"
                : $"{Path(parse.CommandResult)} takes: {string.Join(", ", names)}");
        }

        return hints.Distinct(StringComparer.Ordinal);

        static string Path(CommandResult result)
        {
            var names = new Stack<string>();
            for (var r = result; r.Parent is CommandResult parent; r = parent)
                names.Push(r.Command.Name);
            return names.Count == 0 ? "aghub" : string.Join(' ', names);
        }

        static IEnumerable<string> OptionNames(CommandResult result)
        {
            for (SymbolResult? r = result; r is not null; r = r.Parent)
                if (r is CommandResult c)
                    foreach (var o in c.Command.Options.Where(o =>
                                 !o.Hidden && o.Name is not ("--help" or "--version") &&
                                 (ReferenceEquals(c, result) || o.Recursive)))
                        yield return o.Name;
        }
    }

    /// <summary>The optimal string alignment distance: edits, a swap of two neighbours counting one.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1][];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i] = new int[b.Length + 1];
            d[i][0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
            d[0][j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i][j] = Math.Min(Math.Min(d[i - 1][j] + 1, d[i][j - 1] + 1), d[i - 1][j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i][j] = Math.Min(d[i][j], d[i - 2][j - 2] + 1);
            }

        return d[a.Length][b.Length];
    }

    /// <summary>
    ///     The hook run's arguments when the command line is <c>[global options] hook ...</c> with no help request, else
    ///     null (the parser takes it).
    /// </summary>
    public static string[]? HookArgs(string[] args)
    {
        var globals = new GlobalOptions().All.ToList();
        var i = 0;
        while (i < args.Length && globals.FirstOrDefault(o =>
                   string.Equals(o.Name, args[i], StringComparison.Ordinal) ||
                   o.Aliases.Contains(args[i], StringComparer.Ordinal)) is
            { } option)
            i += option is Option<bool> ? 1 : 2;
        if (i >= args.Length || !string.Equals(args[i], "hook", StringComparison.Ordinal))
            return null;
        var rest = args[(i + 1)..];
        return rest.Any(a => a is "--help" or "-h" or "-?" or "/?") ? null : rest;
    }

    /// <summary>The command tree as the parser sees it, for tests that walk every verb.</summary>
    public static RootCommand Tree(CliHost host)
    {
        return Build(host, new GlobalOptions(), InstallHost.ThisPc);
    }

    private static RootCommand Build(CliHost host, GlobalOptions globals, InstallHost install)
    {
        var root = new RootCommand(
            "aghub - the Agents Hub client: tasks, notes, links, the session capsule, and the memory as facts and a graph. TOON output, --json for programs.");
        foreach (var o in globals.All)
            root.Options.Add(o);
        Bind bind = (command, write, body) =>
            command.SetAction((parse, ct) => ExecuteAsync(new Invocation(host, parse, globals, ct), write, body));
        foreach (var verb in (Command[])
                 [
                     ReadVerbs.Ready(bind), ReadVerbs.List(bind), ReadVerbs.Show(bind), ReadVerbs.Find(bind),
                     ReadVerbs.Pack(bind), ReadVerbs.History(bind), ReadVerbs.Capsule(bind), ReadVerbs.Projects(bind),
                     WriteVerbs.Add(bind), WriteVerbs.Update(bind), WriteVerbs.Note(bind),
                     WriteVerbs.Claim(bind, false), WriteVerbs.Claim(bind, true),
                     WriteVerbs.Close(bind), WriteVerbs.Reopen(bind), WriteVerbs.Label(bind), WriteVerbs.Link(bind),
                     WriteVerbs.RepairBlocked(bind),
                     ProjectVerbs.Project(bind), ProjectVerbs.Repo(bind), ImportVerbs.Import(bind),
                     BackupVerbs.Backup(bind),
                     FactVerbs.Fact(bind), MemoryVerbs.Memory(bind), GraphVerbs.Graph(bind), AtlasVerbs.Atlas(bind),
                     SiteVerbs.Site(bind), PerfVerbs.Perf(bind), InstallVerbs.Install(host, install), Hook(host)
                 ])
            root.Subcommands.Add(verb);
        return root;
    }

    private static async Task<int> ExecuteAsync(Invocation run, bool write, Func<Invocation, Task<int>> body)
    {
        try
        {
            var exit = await body(run).ConfigureAwait(false);
            if (exit == Exit.Ok)
                await OfflineWrites.AfterSuccessAsync(run).ConfigureAwait(false);
            return exit;
        }
        catch (RpcException ex) when (write && ex.StatusCode == StatusCode.Unavailable && run.Sent is { } sent &&
                                      run.Queue is { } queue)
        {
            return await OfflineWrites.QueueAsync(run, queue, sent.Rpc, sent.Request).ConfigureAwait(false);
        }
        catch (UsageException ex)
        {
            await run.Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return Exit.CouldNotRun;
        }
        catch (RpcException ex)
        {
            return await ReportAsync(run.Error, ex, write, run.CallDeadline).ConfigureAwait(false);
        }
    }

    /// <summary>Refusals exit 1 with the hub's message; transport failures exit 2 and say whether a write may have landed.</summary>
    private static async Task<int> ReportAsync(TextWriter error, RpcException ex, bool write, TimeSpan deadline)
    {
        var (exit, message) = ex.StatusCode switch
        {
            StatusCode.NotFound or StatusCode.FailedPrecondition or StatusCode.Aborted or StatusCode.InvalidArgument
                or StatusCode.AlreadyExists
                or StatusCode.OutOfRange => (Exit.Refused, ex.Status.Detail),
            StatusCode.Unavailable => (Exit.CouldNotRun, write
                ? "hub unavailable - the write was not confirmed; start the hub, check with aghub show, then retry"
                : "hub unavailable - start the hub and retry"),
            StatusCode.DeadlineExceeded => (Exit.CouldNotRun, write
                ? $"hub did not answer within {deadline.TotalSeconds:0} s - the write may have been applied; check with aghub show before retrying"
                : $"hub did not answer within {deadline.TotalSeconds:0} s"),
            // what this hub does not serve (a module not enabled, an rpc not there, an older hub): it could not run
            StatusCode.Unimplemented => (Exit.CouldNotRun,
                ex.Status.Detail.Contains("this hub", StringComparison.Ordinal)
                    ? ex.Status.Detail
                    : $"this hub does not serve the call ({ex.Status.Detail}): it is older than this aghub, or the feature is not enabled on it"),
            _ => (Exit.CouldNotRun, $"hub call failed ({ex.StatusCode}): {ex.Status.Detail}")
        };
        await error.WriteLineAsync($"error: {message}").ConfigureAwait(false);
        return exit;
    }

    /// <summary>For <c>--help</c> only: <c>Program</c> hands a hook run to <c>HookCommand</c> before this parser.</summary>
    private static Command Hook(CliHost host)
    {
        var hook = new Command("hook",
            "Claude Code hooks: the event JSON on stdin, hook output on stdout, always exit 0 (deploy/hooks.settings.json)");
        foreach (var (name, description) in (ReadOnlySpan<(string, string)>)
                 [
                     ("session-start",
                         "SessionStart: registers the session and prints its capsule (a cached one, marked stale, when the hub is down)"),
                     ("prompt",
                         "UserPromptSubmit: prints the placeholder lines the session has not seen yet and the facts linked to the prompt's words"),
                     ("pre-tool",
                         "PreToolUse: prints the rule facts whose trigger the tool call fires (context only, never a decision)"),
                     ("post-tool",
                         "PostToolUse of Read, Edit or Write: prints the facts linked to the file; reports a write under a memory directory"),
                     ("end", "SessionEnd: marks the session ended"),
                     ("subagent-start",
                         "SubagentStart: prints the fact pack of the subagent's dispatch brief, read from the parent's transcript")
                 ])
        {
            var verb = new Command(name, description);
            verb.SetAction(async (_, ct) =>
            {
                await host.Error
                    .WriteLineAsync("error: aghub hook runs from the aghub executable with the event JSON on stdin", ct)
                    .ConfigureAwait(false);
                return Exit.CouldNotRun;
            });
            hook.Subcommands.Add(verb);
        }

        return hook;
    }
}

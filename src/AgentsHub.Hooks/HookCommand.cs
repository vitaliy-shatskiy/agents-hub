using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentsHub.Contracts;
using Grpc.Core;

namespace AgentsHub.Hooks;

/// <summary>
///     <c>aghub hook &lt;verb&gt;</c>: the Claude Code hooks, with the event JSON on stdin. A hook never stands in the
///     session's way: the run ends within its budget (<see cref="BudgetFor" />) of process start, the caller exits 0
///     whatever happens, a hub that is down or too slow costs only the context, and stderr gets at most one line (plus a
///     line of time points under <c>AGHUB_HOOK_TRACE=1</c>). A hub that does not serve the memory rpcs costs a session
///     one call an hour (<see cref="MemorySwitchCache" />).
/// </summary>
public static partial class HookCommand
{
    /// <summary>Under <c>%LOCALAPPDATA%\AgentsHub</c>: one JSON line per hook run its budget cut.</summary>
    public const string CutLogFile = "hook-cuts.jsonl";

    /// <summary>The characters a subagent's fact pack may take (about 750 tokens, D58: 2 characters a token).</summary>
    public const int SubagentPackChars = 1500;

    /// <summary>
    ///     The most of the event that is kept: the fields the hooks read come first in it, a tool's response or a file's new
    ///     content after them. The rest is read and dropped.
    /// </summary>
    public const int MaxInput = 256 * 1024;

    /// <summary>The most of a tool call's arguments the PreToolUse hook sends; the hub matches no more.</summary>
    public const int MaxToolInput = 4000;

    /// <summary>The event field of a typed prompt, and the <c>tool_input</c> field of an <c>Agent</c> call's brief.</summary>
    private const string PromptField = "prompt";

    /// <summary>The hook verb run on <c>UserPromptSubmit</c>.</summary>
    private const string PromptVerb = "prompt";

    /// <summary>The <c>tool_input</c> field of the file a <c>Read</c>, <c>Edit</c> or <c>Write</c> touches.</summary>
    private const string FilePathField = "file_path";

    /// <summary>The longest path of a touched file the hub is asked about.</summary>
    private const int MaxPath = 2048;

    /// <summary>
    ///     How much of a prompt is searched for words, how many go to the hub (it takes the first 12 of 4+ letters) and how
    ///     long one may be.
    /// </summary>
    private const int MaxPromptChars = 4000, MaxWords = 24, MaxWordLength = 64, MinWordLetters = 4;

    /// <summary>The directory name Claude Code gives a memory directory (<c>projects\&lt;slug&gt;\memory</c>).</summary>
    private const string MemoryDirectory = "memory";

    /// <summary>The separators a path's directories are split at.</summary>
    private static readonly char[] PathSeparators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>How many task ids, paths and fact ids of a prompt go to the hub.</summary>
    private const int MaxAnchors = 5;

    /// <summary>
    ///     The most of a cut string value that is decoded: one char takes at most six bytes (a <c>\uXXXX</c> escape), so a
    ///     full window holds <see cref="MaxPromptChars" /> chars, or one fewer when it ends inside an escaped surrogate pair,
    ///     which <see cref="Unescape" /> drops.
    /// </summary>
    private const int MaxCutBytes = MaxPromptChars * 6;

    /// <summary>The whole run's wall-clock budget, counted from process start.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(300);

    /// <summary>
    ///     The <c>prompt</c> run's budget: its search is worth waiting for. It counts from this process's start, while Claude
    ///     Code's timeout for the hook (12 s in the settings) counts from the shell started first; the 2 s between cover that
    ///     start. A run cut by it leaves a line in <see cref="CutLogFile" />; repeated cuts are a defect, not a reason to
    ///     raise it.
    /// </summary>
    public static readonly TimeSpan PromptBudget = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     The longest the <c>prompt</c> run waits for its heartbeat: a hub that accepts the connection but never answers then
    ///     costs each prompt this, not the whole <see cref="PromptBudget" />.
    /// </summary>
    public static readonly TimeSpan HeartbeatCap = TimeSpan.FromSeconds(2);

    /// <summary>The longest the cut log's write may take: the run is already past its budget.</summary>
    private static readonly TimeSpan CutLogCap = TimeSpan.FromMilliseconds(100);

    /// <summary>
    ///     The <c>subagent-start</c> run's budget: the subagent waits for it, so it stays short, yet long enough to read the
    ///     parent's transcript and ask the hub. Claude Code's timeout for it is 3 s in the settings, and the shell's start
    ///     stays outside the budget. A run cut by it leaves a line in <see cref="CutLogFile" />.
    /// </summary>
    public static readonly TimeSpan SubagentBudget = TimeSpan.FromMilliseconds(1900);

    /// <summary>
    ///     The <c>pre-tool</c> run's budget: CLI start and the hub connect take most of <see cref="Budget" />, too little for
    ///     a push. Claude Code's timeout for this hook is 2 s in the settings. A run cut by it leaves a line in
    ///     <see cref="CutLogFile" />.
    /// </summary>
    public static readonly TimeSpan PreToolBudget = TimeSpan.FromMilliseconds(1000);

    /// <summary>The longest <c>git worktree list</c> may take; the run's budget usually ends it first.</summary>
    private static readonly TimeSpan WorktreeCap = TimeSpan.FromMilliseconds(500);

    /// <summary>The arguments of <c>/goal</c> that set no goal: they clear the one Claude Code holds.</summary>
    private static readonly string[] GoalClears = ["clear", "stop", "off", "reset", "none", "cancel"];

    /// <summary>
    ///     The leading tags of prompts Claude Code submits itself (a background task's report, another session's message):
    ///     <c>UserPromptSubmit</c> fires on those too and no input field tells them from a typed prompt. A scheduled or
    ///     <c>/loop</c> prompt carries its own text and counts as typed.
    /// </summary>
    private static readonly string[] NotTypedTags = ["<task-notification", "<cross-session-message"];

    private static readonly char[] AnchorWrap = [.. "\"'`()[]{}<>«»“”‘’*".ToCharArray()];
    private static readonly char[] AnchorEnd = [.. ".,;:!?".ToCharArray()];
    private static readonly SearchValues<char> AnchorKey = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

    private static readonly SearchValues<char> AnchorExtension =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

    /// <summary>
    ///     The arguments of each tool a rule trigger matches, in this order; any other field - a description, an
    ///     <c>old_string</c>, a file's content - is never matched. A tool not named here has no arguments to match.
    /// </summary>
    private static readonly Dictionary<string, string[]> GovernedFields = new(StringComparer.Ordinal)
    {
        ["Bash"] = ["command"], ["PowerShell"] = ["command"],
        ["Grep"] = ["pattern", "path"], ["Glob"] = ["pattern", "path"],
        ["Read"] = [FilePathField], ["Edit"] = [FilePathField], ["Write"] = [FilePathField],
        ["Agent"] = ["subagent_type", PromptField]
    };

    /// <summary>Every tool_input field <see cref="GovernedFields" /> names for some tool: the ones the parse keeps.</summary>
    private static readonly HashSet<string> GovernedNames = [.. GovernedFields.Values.SelectMany(x => x)];

    /// <summary>
    ///     The budget of <c>aghub hook <paramref name="args" /></c>: <see cref="PromptBudget" /> for <c>prompt</c>, else
    ///     <see cref="Budget" />.
    /// </summary>
    public static TimeSpan BudgetFor(string[] args)
    {
        return args switch
        {
            [PromptVerb] => PromptBudget,
            ["subagent-start"] => SubagentBudget,
            ["pre-tool"] => PreToolBudget,
            _ => Budget
        };
    }

    /// <summary>The verbs whose cut runs are logged: a cut there loses context the session was meant to get.</summary>
    private static bool LogsCuts(string[] args)
    {
        return args is [PromptVerb] or ["subagent-start"] or ["pre-tool"];
    }

    /// <summary>Runs <c>aghub hook <paramref name="args" /></c>; returns once done or out of time and never throws.</summary>
    /// <param name="trace">When given, the run's time points; its line goes to stderr last.</param>
    /// <param name="startedUtc">The instant the budget counts from; null = this process's start (tests give their own).</param>
    public static async Task RunAsync(string[] args, Stream stdin, HookHost host, HookTrace? trace = null,
        DateTime? startedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        var started = startedUtc ?? ProcessStartUtc();
        var deadline = DateTime.SpecifyKind(started + BudgetFor(args), DateTimeKind.Utc);
        using var budget =
            new CancellationTokenSource(Max(deadline - host.Clock.GetUtcNow().UtcDateTime, TimeSpan.Zero), host.Clock);
        await RunAsync(args, stdin, host, budget.Token, trace, deadline).ConfigureAwait(false);
        // The calls' deadline and the budget's timer share one instant: a DeadlineExceeded that came first is a cut too.
        if (LogsCuts(args) && (budget.IsCancellationRequested || host.Clock.GetUtcNow().UtcDateTime >= deadline))
            await LogCutAsync(host, args[0], host.Clock.GetUtcNow().UtcDateTime - started).ConfigureAwait(false);
    }

    /// <summary>
    ///     The run under a budget the caller ends: once <paramref name="budget" /> is cancelled every call is given up and
    ///     nothing
    ///     more is added to the context.
    /// </summary>
    /// <param name="deadlineUtc">
    ///     The instant <paramref name="budget" /> ends, sent as every call's deadline: the hub then ends a wait of
    ///     its own while its answer can still be used. Null: the calls carry none.
    /// </param>
    public static async Task RunAsync(string[] args, Stream stdin, HookHost host, CancellationToken budget,
        HookTrace? trace = null, DateTime? deadlineUtc = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(host);
        var verb = args.Length == 1 ? args[0] : string.Join(' ', args);
        try
        {
            if (string.Equals(verb, HookContract.Verb, StringComparison.Ordinal))
            {
                await host.Out.WriteLineAsync(HookContract.Version.ToString(CultureInfo.InvariantCulture))
                    .ConfigureAwait(false);
                return;
            }

            Func<HookRun, Task>? handler = verb switch
            {
                "session-start" => SessionStartAsync,
                PromptVerb => PromptAsync,
                "pre-tool" => PreToolAsync,
                "post-tool" => PostToolAsync,
                "end" => EndAsync,
                "subagent-start" => SubagentStartAsync,
                _ => null
            };
            if (handler is null)
            {
                await host.Error
                    .WriteLineAsync(
                        $"aghub hook: unknown event '{verb}'; use session-start, prompt, pre-tool, post-tool, end or subagent-start")
                    .ConfigureAwait(false);
                return;
            }

            var input = await ReadInputAsync(stdin, budget).ConfigureAwait(false);
            trace?.Mark("input");
            if (input is not null)
                await handler(new HookRun(host, input, budget, trace, deadlineUtc)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await host.Error.WriteLineAsync($"aghub hook {verb}: {OneLine(ex)}").ConfigureAwait(false);
        }

        if (trace is not null)
        {
            trace.Mark("end");
            await host.Error.WriteLineAsync($"aghub hook {verb}: {trace.Line()}").ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Appends the line of a run its budget cut to <see cref="CutLogFile" /> under <c>%LOCALAPPDATA%\AgentsHub</c>
    ///     (variable unset: nothing). Sessions append at once, so the file is shared for writing. A write that fails or
    ///     outlasts <see cref="CutLogCap" /> costs one stderr line.
    /// </summary>
    public static async Task LogCutAsync(HookHost host, string verb, TimeSpan ran)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Env("LOCALAPPDATA") is not { Length: > 0 } local)
            return;
        var dir = Path.Combine(local, "AgentsHub");
        using var cap = new CancellationTokenSource(CutLogCap, host.Clock);
        try
        {
            Directory.CreateDirectory(dir);
            var line = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
                $"{{\"at\":\"{host.Clock.GetUtcNow().UtcDateTime:O}\",\"verb\":\"{verb}\",\"ms\":{ran.TotalMilliseconds:0}}}\n"));
            var file = new FileStream(Path.Combine(dir, CutLogFile), FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite, 4096, true);
            await using var closing = file.ConfigureAwait(false);
            await file.WriteAsync(line, cap.Token).ConfigureAwait(false);
        }
        // Every failure, a refused path included: the run is already over and must still exit 0.
        catch (Exception ex)
        {
            await host.Error.WriteLineAsync($"aghub hook {verb}: cut log not written: {ex.Message}")
                .ConfigureAwait(false);
        }
    }

    private static DateTime ProcessStartUtc()
    {
        using var self = Process.GetCurrentProcess();
        return self.StartTime.ToUniversalTime();
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b)
    {
        return a > b ? a : b;
    }

    private static string OneLine(Exception ex)
    {
        return (ex is RpcException rpc ? $"hub refused ({rpc.StatusCode}): {rpc.Status.Detail}" : ex.Message)
            .ReplaceLineEndings(" ");
    }

    /// <summary>
    ///     One hook run: the event, the hub, and the budget every call shares (<paramref name="deadline" />: its end, each
    ///     call's
    ///     deadline; null for none).
    /// </summary>
    private sealed class HookRun(
        HookHost host,
        HookInput input,
        CancellationToken ct,
        HookTrace? trace,
        DateTime? deadline = null)
    {
        private readonly MemorySwitchCache? _switches = MemorySwitchCache.For(host.Env);

        public HookTrace? Trace => trace;
        public HookHost Host => host;
        public HookInput Input => input;
        public CancellationToken Ct => ct;
        public DateTime? Deadline => deadline;

        /// <summary>
        ///     The same run under <paramref name="token" />, its calls' deadline at most <paramref name="cap" /> from now on
        ///     the host's clock.
        /// </summary>
        public HookRun Within(CancellationToken token, TimeSpan cap)
        {
            var end = host.Clock.GetUtcNow().UtcDateTime + cap;
            return new HookRun(host, input, token, trace, deadline is { } d && d < end ? d : end);
        }

        /// <summary>The caller's provenance, with the session, directory and model of the event.</summary>
        public Envelope Envelope()
        {
            var e = CallerEnvelope.FromEnvironment(host.Env, input.Cwd);
            e.Session = input.SessionId;
            e.Model = input.Model ?? "";
            return e;
        }

        /// <summary>
        ///     <see cref="Envelope" /> with the push's session (<see cref="HookInput.PushSession" />): a push, a pack and
        ///     their acknowledgements.
        /// </summary>
        public Envelope PushEnvelope()
        {
            var e = Envelope();
            e.Session = input.PushSession;
            return e;
        }

        /// <summary>
        ///     The reply; null when the hub is out of reach or the run's budget ran out first (the budget is the only
        ///     deadline).
        /// </summary>
        public async Task<T?> CallAsync<T>(Func<Hub.HubClient, CallOptions, AsyncUnaryCall<T>> call) where T : class
        {
            try
            {
                var reply = await call(new Hub.HubClient(host.Connect()),
                    new CallOptions(deadline: deadline, cancellationToken: ct)).ResponseAsync.ConfigureAwait(false);
                trace?.Mark("rpc");
                return reply;
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded
                                              or StatusCode.Cancelled)
            {
                return null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return null;
            }
        }

        /// <summary>
        ///     The session's heartbeat. A hub that does not know the session (its start never reached it) would refuse every
        ///     prompt, so the session is registered here silently and the heartbeat sent again. It is a member, not a method
        ///     taking the run: the project catalog takes every async method whose first parameter is the run for a hook verb.
        /// </summary>
        public async Task<HeartbeatReply?> HeartbeatAsync()
        {
            var request = new HeartbeatRequest { Envelope = Envelope() };
            try
            {
                return await CallAsync((hub, options) => hub.HeartbeatAsync(request, options)).ConfigureAwait(false);
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
            {
                var start = new SessionStartRequest { Envelope = Envelope(), Source = "" };
                if (await CallAsync((hub, options) => hub.SessionStartAsync(start, options))
                        .ConfigureAwait(false) is null)
                    return null;
                return await CallAsync((hub, options) => hub.HeartbeatAsync(request, options)).ConfigureAwait(false);
            }
        }

        /// <summary>
        ///     The reply of a memory rpc; null when the hub is out of reach, the run's budget ran out first, or the hub does not
        ///     serve <paramref name="feature" /> - which it is then not asked again while the session's marker holds.
        /// </summary>
        public async Task<T?> MemoryAsync<T>(string feature,
            Func<HubMemory.HubMemoryClient, CallOptions, AsyncUnaryCall<T>> call) where T : class
        {
            if (_switches?.IsOff(input.SessionId, feature) == true)
                return null;
            try
            {
                var reply = await call(new HubMemory.HubMemoryClient(host.Connect()),
                    new CallOptions(deadline: deadline, cancellationToken: ct)).ResponseAsync.ConfigureAwait(false);
                trace?.Mark("rpc");
                return reply;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented)
            {
                _switches?.MarkOff(input.SessionId, feature);
                return null;
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded
                                              or StatusCode.Cancelled)
            {
                return null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return null;
            }
        }


        /// <summary>Writes the hook output that adds <paramref name="context" /> to Claude's context.</summary>
        public async Task PrintAsync(string eventName, string context)
        {
            using var json = new MemoryStream();
            using (var w = new Utf8JsonWriter(json))
            {
                w.WriteStartObject();
                w.WriteStartObject("hookSpecificOutput");
                w.WriteString("hookEventName", eventName);
                w.WriteString("additionalContext", context);
                w.WriteEndObject();
                w.WriteEndObject();
            }

            await host.Out.WriteLineAsync(Encoding.UTF8.GetString(json.ToArray())).ConfigureAwait(false);
            // Delivered before anything is acknowledged, so the flush is not cancelled with the budget.
            await host.Out.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            trace?.Mark("print");
        }

        /// <summary>
        ///     Prints the hub's push lines, the session's goal line first, then acknowledges them: the hub records a fact as sent
        ///     only on that word, so lines dropped here (past the deadline or over the call's limit) or a reply that never
        ///     arrived leave the fact pushable. The acknowledgement shares the run's budget; a cut one only lets the facts be
        ///     pushed again. A push id of 0 means an older hub that has already recorded them: nothing to acknowledge.
        /// </summary>
        public async Task PrintPushAsync(string eventName, PushReply? reply)
        {
            // Goal and facts are one reply under one push id: printed whole or not at all, so the acknowledgement covers both.
            var goal = reply is { HasGoal: true } && GoalPin.OneLine(reply.Goal) is { Length: > 0 } pinned
                ? GoalPin.Line(pinned)
                : "";
            var context = PushContext(reply, goal);
            // Lines that arrive with the deadline are dropped.
            if (context.Length == 0 || ct.IsCancellationRequested)
                return;
            await PrintAsync(eventName, context).ConfigureAwait(false);
            if (reply!.PushId == 0)
                return;
            var ack = new PushAckRequest { Envelope = PushEnvelope(), PushId = reply.PushId };
            await MemoryAsync(MemorySwitchCache.Push, (hub, options) => hub.PushAckAsync(ack, options))
                .ConfigureAwait(false);
        }

        /// <summary>The goal line, then the reply's lines; empty for no reply or one over the call's budget.</summary>
        private static string PushContext(PushReply? reply, string goal)
        {
            if (reply is null || !PushLimits.Fits(reply.Text, goal))
                return "";
            var text = reply.Text.TrimEnd('\n');
            return goal.Length > 0 && reply.Text.Length > 0 ? goal + "\n" + text : goal + text;
        }
    }
}

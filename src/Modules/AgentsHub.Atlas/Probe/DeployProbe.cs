using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Probe;

/// <summary>
/// The read-only deployment probe (D174): what the machine shows of what the install script declares; it never
/// writes, starts or stops anything. Without an answer in time nothing is observed. "Absent" is said only of what was
/// asked. Secrets stay on the machine: of the service's command line only the executable is kept, and of its
/// environment only names, plus values the script marks as a path or the pipe name.
/// </summary>
public static partial class DeployProbe
{
    public const string Origin = "parser:deploy-probe";

    private const string Match = "match";
    private const string Mismatch = "mismatch";
    private const string Absent = "absent";
    private const string Present = "present";
    private const string NoVerdict = "none";
    private const string Unreadable = "unread";

    private static readonly Regex ServiceName =
        new("^[A-Za-z0-9][A-Za-z0-9_.-]{0,79}$", RegexOptions.None, Regex.InfiniteMatchTimeout);

    private static readonly Regex PathShape = new(@"^(?:%\w+%|[A-Za-z]:)\\", RegexOptions.None,
        Regex.InfiniteMatchTimeout);

    private static readonly Regex PlainPath = new(@"^(?:%\w+%|[A-Za-z]:)\\[^;=@\p{C}]*$", RegexOptions.None,
        Regex.InfiniteMatchTimeout);

    private static readonly Regex PlainName = new(@"^[\w.\-]{1,256}$", RegexOptions.None, Regex.InfiniteMatchTimeout);

    private static readonly Seen None = new("", NoVerdict);

    /// <summary>Asked and not read: the node is "not observed", never "both".</summary>
    private static readonly Seen Unread = new("", Unreadable);

    private static readonly string[] RightOrder = ["R", "W", "RX", "M", "F"];

    /// <summary>The access right words of a rule, strongest first, and the short right each stands for.</summary>
    private static readonly (string Word, string Right)[] RightWords =
        [("FullControl", "F"), ("Modify", "M"), ("ReadAndExecute", "RX"), ("Write", "W"), ("Read", "R")];

    private static readonly Regex ExecutableName =
        new(@"\.(?:exe|cmd|bat|com)$", RegexOptions.IgnoreCase, Regex.InfiniteMatchTimeout);

    public static TimeSpan Timeout { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Probes machine for decl; with no answer within timeout or a failing machine every fact is not observed.
    /// </summary>
    public static async Task<IReadOnlyList<NodeAttrDraft>> RunAsync(DeployDeclaration decl, IDeployMachine machine,
        TimeSpan? timeout = null,
        DateTimeOffset? at = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decl);
        ArgumentNullException.ThrowIfNull(machine);
        Observation? o = null;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var work = Task.Run(() => ReadAsync(decl, machine, cts.Token), cts.Token);
        var done = await Task.WhenAny(work, Task.Delay(timeout ?? Timeout, ct)).ConfigureAwait(false);
        if (done == work && work.IsCompletedSuccessfully)
        {
            o = await work.ConfigureAwait(false);
        }
        else
        {
            if (done == work && work.IsFaulted)
                Trace.TraceWarning(
                    $"deploy probe: the machine could not be read, nothing is observed: {work.Exception.GetBaseException()}");
            await cts.CancelAsync()
                .ConfigureAwait(false); // the reads stop at their next check; nothing they found is used
        }

        return Rows(decl, o, at ?? TimeProvider.System.GetUtcNow(), machine);
    }

    private static async Task<Observation?> ReadAsync(DeployDeclaration decl, IDeployMachine m, CancellationToken ct)
    {
        if (decl.Service is { } svc && !ServiceName.IsMatch(svc))
            return null; // a name that is no plain service name is never asked
        var acct = decl.AccountTpl ?? decl.Account;
        var bin = decl.BinRootTpl ?? decl.BinRoot;
        var o = new Observation { Asked = AskedOf(decl, acct, bin) };
        if (decl.Service is { } name)
            await ReadServiceAsync(decl, m, name, o, ct).ConfigureAwait(false);
        var inst = InstalledValues(decl, o);
        foreach (var t in decl.Dirs.Select(p => decl.DirTpl.GetValueOrDefault(p) ?? p)
                     .Where(t => Fixed(DeployScript.Literal(t))))
        {
            ct.ThrowIfCancellationRequested();
            if (DeployScript.Fill(t, inst) is { } p)
                o.Paths[Norm(m, p)] = m.Path(m.Expand(p));
        }

        if (o.Asked.Contains("pipe"))
            o.Pipe = m.Pipe(decl.Pipe!);
        if (o.Asked.Contains("account") && DeployScript.Fill(acct!, inst) is { } an)
            o.Account = m.Account(an);
        if (o.Asked.Contains("versions") && DeployScript.Fill(bin!, inst) is { } b)
            o.Versions = m.Versions(m.Expand(b));
        return o;
    }

    /// <summary>
    ///     What the declaration lets the probe ask: paths always, the rest when declared with a fixed name.
    /// </summary>
    private static HashSet<string> AskedOf(DeployDeclaration decl, string? acct, string? bin)
    {
        var asked = new HashSet<string>(StringComparer.Ordinal) { "paths" };
        if (decl.Service is not null)
            asked.Add("service");
        if (decl.Pipe is not null && Fixed(decl.Pipe))
            asked.Add("pipe");
        if (acct is not null && Fixed(DeployScript.Literal(acct)))
            asked.Add("account");
        if (bin is not null && Fixed(DeployScript.Literal(bin)))
            asked.Add("versions");
        return asked;
    }

    private static async Task ReadServiceAsync(DeployDeclaration decl, IDeployMachine m, string name, Observation o,
        CancellationToken ct)
    {
        o.Service = await m.ServiceAsync(name, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        o.Failure = await m.FailureAsync(name, ct).ConfigureAwait(false);
        if (o.Service is not { } s)
            return;
        o.EnvNames = [.. s.Environment.Select(l => l.Split('=', 2)[0])];
        // only what the install script marks as a path or the pipe name: every other value stays on the machine
        var readable = decl.Readable
            .Where(n => Regex.IsMatch(n, @"^\w+$", RegexOptions.None, Regex.InfiniteMatchTimeout) &&
                        !DeployScript.SecretName.IsMatch(n)).ToHashSet(StringComparer.Ordinal);
        foreach (var kv in s.Environment.Select(l => l.Split('=', 2)))
            if (kv.Length == 2 && readable.Contains(kv[0]) && Storable(decl, kv[0], kv[1]))
                o.Env[kv[0]] = kv[1];
    }

    /// <summary>
    /// A value is stored only in the shape the script declares (a plain path or pipe name, nothing appended);
    /// any other stays on the machine.
    /// </summary>
    private static bool Storable(DeployDeclaration decl, string name, string value)
    {
        var fact = decl.Facts.FirstOrDefault(f =>
            f.Probe is { K: "reg.name" } ask && string.Equals(ask.Name, name, StringComparison.Ordinal));
        return fact is not null &&
               (PathShape.IsMatch(fact.Declared) ? PlainPath.IsMatch(value) : PlainName.IsMatch(value));
    }

    private static bool Fixed(string p)
    {
        return !Regex.IsMatch(p, "[{}*\u0001\u0002<>]", RegexOptions.None, Regex.InfiniteMatchTimeout);
    }

    private static string Norm(IDeployMachine m, string p)
    {
        return m.Expand(p).ToUpperInvariant().TrimEnd('\\');
    }

    /// <summary>
    ///     What this installation was registered with, per script argument, cut out by the literal text around it.
    /// </summary>
    private static Dictionary<string, string> InstalledValues(DeployDeclaration decl, Observation? o)
    {
        var inst = new Dictionary<string, string>(StringComparer.Ordinal);
        if (o is null)
            return inst;
        foreach (var src in decl.Sources)
        {
            var n = DeployScript.ParamsIn(src.Tpl)[0];
            var v = string.Equals(src.From, "env", StringComparison.Ordinal)
                ? o.Env.GetValueOrDefault(src.Name!)
                : o.Service?.StartName;
            if (string.IsNullOrEmpty(v) || inst.ContainsKey(n))
                continue;
            var parts = Regex.Split(src.Tpl, "\u0003\\w+\u0004", RegexOptions.None, Regex.InfiniteMatchTimeout);
            var (pre, suf) = (parts[0], parts.Length > 1 ? parts[1] : "");
            if (v.Length > pre.Length + suf.Length && v.StartsWith(pre, StringComparison.OrdinalIgnoreCase) &&
                v.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
                inst[n] = v[pre.Length..^suf.Length].TrimEnd('\\');
        }

        return inst;
    }

    private static string RightOf(string fs)
    {
        foreach (var (word, right) in RightWords)
            if (fs.Contains(word, StringComparison.Ordinal))
                return right;
        return fs;
    }

    /// <summary>
    /// The executable of a service's command line and whether it was read whole. No argument is ever kept: unquoted,
    /// only the first word is taken (a later word ending in .exe is not trusted), and one like a switch is dropped.
    /// </summary>
    internal static (string Path, bool Whole) Executable(string? imagePath)
    {
        var t = (imagePath ?? "").Trim();
        if (t.StartsWith('"', StringComparison.Ordinal))
        {
            var end = t.IndexOf('"', 1, StringComparison.Ordinal);
            if (end > 0)
                return (t[1..end], true);
            t = t[1..].TrimStart();
        }

        var cut = 0;
        while (cut < t.Length && !char.IsWhiteSpace(t[cut]))
            cut++;
        var first = t[..cut];
        if (first.Length > 0 && (first[0] is '-' or '/' || first.Contains('=', StringComparison.Ordinal)))
            return ("", false); // a line that opens with a switch names no executable
        return (first, first.Length == 0 || ExecutableName.IsMatch(first));
    }

    [SuppressMessage("Globalization", "CA1308",
        Justification = "the state and start mode words are shown in lowercase")]
    private static string Lower(string s)
    {
        return s.ToLowerInvariant();
    }

    /// <summary>
    /// Per deployment node: mismatch when a fact differs or an installed service lacks a declared one, "not observed"
    /// when nothing was observed, else "both".
    /// </summary>
    private static IReadOnlyList<NodeAttrDraft> Rows(DeployDeclaration decl, Observation? o, DateTimeOffset at,
        IDeployMachine m)
    {
        var inst = InstalledValues(decl, o);
        return
        [
            .. DeployScriptParser.NodesOf(decl).Select(node =>
                new NodeAttrDraft(node.Node.Ref, NodeRow(node.Facts, decl, o, inst, m, at)))
        ];
    }

    private static string NodeRow(IEnumerable<KeyValuePair<string, DeployFact>> facts, DeployDeclaration decl,
        Observation? o, Dictionary<string, string> inst, IDeployMachine m, DateTimeOffset at)
    {
        var declared = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var observed = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var installed = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var overridden = new SortedSet<string>(StringComparer.Ordinal);
        var states = new List<string>();
        foreach (var (key, f) in facts)
        {
            declared[key] = f.Declared;
            var seen = Observe(f, decl, o, inst, m);
            states.Add(string.Equals(seen.State, Absent, StringComparison.Ordinal) && o?.Service is not null
                ? Mismatch
                : seen.State);
            if (seen.State is not (NoVerdict or Unreadable) ||
                seen.Observed.Length > 0) // a read that failed is said, with no verdict
                observed[key] = seen.Observed;
            if (seen.Installed is { } i)
                installed[key] = i;
            if (seen.Over)
                overridden.Add(key);
        }

        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["declared"] = declared,
            ["installed"] = installed.Count > 0 ? installed : null,
            ["observed"] = observed.Count > 0 ? observed : null,
            ["state"] = NodeState(states),
            ["observedAt"] = at.ToString("O", CultureInfo.InvariantCulture)
        };
        if (overridden.Count > 0)
            row["overriddenAtInstall"] = overridden;
        return AttrJson.Canonical(JsonSerializer.Serialize(row));
    }

    private static string NodeState(List<string> states)
    {
        if (states.Contains(Mismatch, StringComparer.Ordinal))
            return Mismatch;
        if (states.TrueForAll(s => string.Equals(s, NoVerdict, StringComparison.Ordinal))
            || states.Contains(Absent, StringComparer.Ordinal) || states.Contains(Unreadable, StringComparer.Ordinal))
            return "not observed";
        return "both";
    }

    private sealed class Observation
    {
        public required HashSet<string> Asked { get; init; }
        public ProbedService? Service { get; set; }
        public string? Failure { get; set; }
        public List<string>? EnvNames { get; set; }
        public Dictionary<string, string> Env { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ProbedPath?> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool? Pipe { get; set; }
        public ProbedAccount? Account { get; set; }
        public IReadOnlyList<string>? Versions { get; set; }
    }

    private sealed record Seen(string Observed, string State, string? Installed = null, bool Over = false);
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The first install's write-ahead journal: each step's intent, with every object it may make marked found or not,
///     is written before the step touches anything, and its done mark after. Every write is atomic.
/// </summary>
public sealed class FirstInstallJournal
{
    private const int Version = 1;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private static readonly string[] Writers = [WellKnownSids.LocalSystem, WellKnownSids.Administrators];
    private readonly IFiles _files;
    private readonly List<JournalStep> _steps;

    private FirstInstallJournal(IFiles files, string path, IReadOnlyList<string> made, List<JournalStep> steps)
    {
        _files = files;
        Path = path;
        Made = made;
        _steps = steps;
    }

    public string Path { get; }

    /// <summary>The directories the journal made for its own file, outermost first.</summary>
    public IReadOnlyList<string> Made { get; }

    public IReadOnlyList<JournalStep> Steps => _steps;

    /// <summary>
    ///     The journal a run left at <paramref name="path" />, none, or why it cannot be read. A journal or directory that
    ///     anyone besides SYSTEM and Administrators owns or may write is never parsed: whoever could write it could name what
    ///     the undo deletes.
    /// </summary>
    public static JournalRead Read(IFiles files, IAccessControl acl, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(acl);
        if (files.Stat(path) is null)
            return new NoJournal();
        if (TrustProblem(acl, path) is { } problem)
            return new JournalUntrusted(problem);
        try
        {
            var root = JsonNode.Parse(files.Read(path)) as JsonObject ?? throw new InvalidDataException("no JSON object");
            if (root["version"]?.GetValue<int>() != Version)
                throw new InvalidDataException("not version 1");
            var made = Strings(root["made"]);
            var steps = (root["steps"] as JsonArray ?? throw new InvalidDataException("no steps"))
                .Select(s => StepOf(s as JsonObject ?? throw new InvalidDataException("a step is not an object"))).ToList();
            return new JournalFound(new FirstInstallJournal(files, path, made, steps));
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or FormatException || PortFailure.Is(e))
        {
            return new JournalUnreadable(e.Message.Trim());
        }
    }

    /// <summary>Why the file or its directory is not closed to SYSTEM and Administrators; null when both are. Fails closed.</summary>
    private static string? TrustProblem(IAccessControl acl, string path)
    {
        try
        {
            return WriteAccess.Problem(acl, path, Writers) ??
                   WriteAccess.Problem(acl, System.IO.Path.GetDirectoryName(path) ?? path, Writers);
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return $"{path}: its access list cannot be read ({e.Message.Trim()})";
        }
    }

    /// <summary>
    ///     Starts the journal of a new run: makes its directory (recording what it made) closed to SYSTEM and Administrators,
    ///     and writes it with no step.
    /// </summary>
    public static FirstInstallJournal Begin(IFiles files, IAccessControl acl, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(acl);
        List<string> made = [];
        for (var dir = System.IO.Path.GetDirectoryName(path); dir is not null && files.Stat(dir) is null; dir = System.IO.Path.GetDirectoryName(dir))
            made.Insert(0, dir);
        foreach (var dir in made)
            files.CreateDirectory(dir);
        if (made.Count > 0)
        {
            // nobody else may plant or change what the undo reads
            acl.Protect(made[^1], [.. Writers.Select(s => WellKnown.Tree(s, WellKnown.FullMask))]);
            acl.SetOwner(made[^1], WellKnownSids.Administrators);
        }

        var journal = new FirstInstallJournal(files, path, made, []);
        journal.Save();
        return journal;
    }

    /// <summary>True when the journal made the directory: an existing directory it made was not found by the run.</summary>
    public bool MadeItself(string directory)
    {
        return Made.Any(d => string.Equals(d.TrimEnd('\\'), directory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Writes the step's intent with the objects it may make, before the step changes anything.</summary>
    public void Intent(string step, IReadOnlyList<JournalObject> objects)
    {
        _steps.Add(new JournalStep(step, objects, false));
        Save();
    }

    public void Done()
    {
        _steps[^1] = _steps[^1] with { Done = true };
        Save();
    }

    /// <summary>Deletes the file, then the directories the journal made for it while they are empty, innermost first.</summary>
    public void Delete()
    {
        if (_files.Stat(Path) is not null)
            _files.Delete(Path);
        foreach (var dir in Made.Reverse())
            if (_files.Stat(dir) is { IsDirectory: true } && _files.List(dir).Count == 0)
                _files.DeleteTree(dir);
    }

    private void Save()
    {
        var root = new JsonObject
        {
            ["version"] = Version,
            ["made"] = new JsonArray([.. Made.Select(d => JsonValue.Create(d))]),
            ["steps"] = new JsonArray([.. _steps.Select(JsonNode? (s) => StepNode(s))]),
        };
        _files.WriteAtomic(Path, Encoding.UTF8.GetBytes(root.ToJsonString(Indented)));
    }

    private static JsonObject StepNode(JournalStep step)
    {
        return new JsonObject
        {
            ["step"] = step.Step,
            ["done"] = step.Done,
            ["objects"] = new JsonArray([.. step.Objects.Select(JsonNode? (o) => new JsonObject
            {
                ["kind"] = o.Kind,
                ["target"] = o.Target,
                ["existed"] = o.Existed,
                ["sid"] = o.Sid,
                ["before"] = new JsonArray([.. o.BeforeOrEmpty.Select(b => JsonValue.Create(b))]),
            })]),
        };
    }

    private static JournalStep StepOf(JsonObject node)
    {
        var objects = (node["objects"] as JsonArray ?? throw new InvalidDataException("a step has no objects"))
            .Select(o => o as JsonObject ?? throw new InvalidDataException("an object is not an object"))
            .Select(o => new JournalObject(Text(o, "kind"), Text(o, "target"),
                o["existed"]?.GetValue<bool>() ?? throw new InvalidDataException("an object has no existed"),
                o["sid"]?.GetValue<string>(), Strings(o["before"])))
            .ToList();
        return new JournalStep(Text(node, "step"), objects, node["done"]?.GetValue<bool>() ?? false);
    }

    private static string Text(JsonObject node, string name)
    {
        return node[name]?.GetValue<string>() ?? throw new InvalidDataException($"no {name}");
    }

    private static List<string> Strings(JsonNode? node)
    {
        return node is JsonArray array
            ? [.. array.Select(n => n?.GetValue<string>() ?? throw new InvalidDataException("a null in a list"))]
            : [];
    }
}

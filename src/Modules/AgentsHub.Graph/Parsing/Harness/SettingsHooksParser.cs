using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// settings-hooks: hooks wired by settings.json and declared by hook manifests, as hook nodes keyed
/// &lt;event&gt;:&lt;id&gt;, so both meet on one node. An inline command is keyed by a hash of its values, so
/// reformatting keeps it. A script that resolves to no file stays as an unresolved node: the wiring is real.
/// A file not shaped as expected throws FormatException and keeps its previous edges.
/// </summary>
public sealed partial class SettingsHooksParser(HarnessSetup setup) : IGraphParser
{
    /// <summary>The system folders Claude Code reads managed settings from.</summary>
    private static readonly string[] ManagedDirs =
        ["C:/Program Files/ClaudeCode", "/Library/Application Support/ClaudeCode", "/etc/claude-code"];

    public string Name => "settings-hooks";

    public bool Accepts(string path)
    {
        return HarnessText.IsOneOf(path, setup.Options.SettingsFiles) ||
               HarnessText.IsOneOf(path, setup.Options.HookManifests);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        using var doc = Json(text, input.Path);
        return HarnessText.IsOneOf(input.Path, setup.Options.HookManifests)
            ? Manifest(input, text, doc.RootElement)
            : Settings(input, text, doc.RootElement);
    }

    [GeneratedRegex(@"([A-Za-z0-9_.-]+)\.(?:js|mjs|cjs|ps1|py|sh)\b")]
    private static partial Regex ScriptName();

    [GeneratedRegex(
        @"""(?<t>[^""]+\.(?:js|mjs|cjs|ps1|py|sh))""|'(?<t>[^']+\.(?:js|mjs|cjs|ps1|py|sh))'|(?<t>[^\s""']+\.(?:js|mjs|cjs|ps1|py|sh))\b")]
    private static partial Regex ScriptToken();

    [GeneratedRegex(@"^(node|pwsh|powershell|python|bash)(\.exe)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ShellExecutable();

    [GeneratedRegex(@"@[A-Za-z]+$")]
    private static partial Regex EventSuffix();

    internal static JsonDocument Json(string text, string path)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{path}: not valid JSON (line {ex.LineNumber + 1}): {ex.Message}", ex);
        }

        var kind = doc.RootElement.ValueKind;
        if (kind != JsonValueKind.Object)
        {
            doc.Dispose();
            throw new FormatException($"{path}: the JSON is a {kind}, not an object");
        }

        return doc;
    }

    private ParseResult Settings(ParseInput input, string text, JsonElement root)
    {
        var file = HarnessText.FileOf(input);
        var hits = new List<(NodeRef, NodeDraft, string, int?)>();
        var attrs = new List<NodeAttrDraft>();
        var attributed = new HashSet<NodeRef>();
        var next = new Dictionary<string, int>(StringComparer.Ordinal);
        var scope = ScopeOf(input.Path, setup.Options.Home);
        foreach (var entry in Entries(input.Path, text, root))
        {
            foreach (var hook in entry.Hooks)
            {
                hits.Add((file, hook, EdgeKinds.Runs, entry.Line));
                if (entry.ScriptToken is { } token)
                    hits.Add((hook.Ref, RunTarget(token, input.Path), EdgeKinds.Runs, entry.Line));
            }

            // an entry the host or a foreign manifest hook wires is the manifest's row; other scripts follow the
            // event's manifest hooks
            if (entry.Impl is not ("script" or "shell") || entry.Hooks.Count != 1)
                continue;
            var manifestIds = setup.Catalog.ManifestHookIds(entry.Event);
            var only = entry.Hooks[0];
            if ((entry.Impl == "script" && manifestIds.Contains(only.Label)) || !attributed.Add(only.Ref))
                continue;
            var order = next[entry.Event] = next.GetValueOrDefault(entry.Event, manifestIds.Count) + 1;
            attrs.Add(new NodeAttrDraft(only.Ref, PipelineAttr(entry.Event, order, entry.Matcher, null, null,
                entry.Impl == "script" ? "script" : "command", entry.Impl, scope), entry.Line));
        }

        return HarnessText.Collect(hits) with { Attrs = attrs };
    }

    /// <summary>
    /// The scope of a settings file by its path alone: managed, user, project, local or unknown.
    /// </summary>
    internal static string ScopeOf(string path, string home)
    {
        var p = Resolved(path);
        var slash = p.LastIndexOf('/', StringComparison.Ordinal);
        var name = p[(slash + 1)..];
        var dir = slash > 0 ? p[..slash] : "";
        if (IsManagedDir(dir) && string.Equals(name, "managed-settings.json", HarnessText.PathComparison))
            return "managed";
        var parentSlash = dir.LastIndexOf('/', StringComparison.Ordinal);
        if (parentSlash > 0 && string.Equals(dir[(parentSlash + 1)..], "managed-settings.d", HarnessText.PathComparison)
                            && IsManagedDir(dir[..parentSlash]) && name.EndsWith(".json", HarnessText.PathComparison))
            return "managed";
        var dirSlash = dir.LastIndexOf('/', StringComparison.Ordinal);
        if (dirSlash < 0 || !string.Equals(dir[(dirSlash + 1)..], ".claude", HarnessText.PathComparison))
            return "unknown";
        var inHome = string.Equals(dir[..dirSlash], Resolved(home), HarnessText.PathComparison);
        if (string.Equals(name, "settings.json", HarnessText.PathComparison))
            return inHome ? "user" : "project";
        return string.Equals(name, "settings.local.json", HarnessText.PathComparison) && !inHome ? "local" : "unknown";
    }

    private static bool IsManagedDir(string dir)
    {
        return ManagedDirs.Any(d => string.Equals(dir, d, HarnessText.PathComparison));
    }

    /// <summary>Normalised with . and .. resolved.</summary>
    private static string Resolved(string path)
    {
        var parts = new List<string>();
        foreach (var part in HarnessText.Norm(path).Split('/'))
        {
            if (part == "." || (part.Length == 0 && parts.Count > 0))
                continue;
            if (part == "..")
            {
                if (parts.Count > 1 || (parts.Count == 1 && parts[0].Length > 0 && !parts[0].EndsWith(':', StringComparison.Ordinal)))
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return HarnessText.Norm(string.Join('/', parts));
    }

    /// <summary>A hook's pipeline attributes (D165); a settings row also carries its file's scope.</summary>
    private static string PipelineAttr(string ev, int order, string? matcher, JsonNode? budgetMs, string? failPolicy,
        string? impl, string? implKind,
        string? scope = null)
    {
        var o = new JsonObject { ["event"] = ev, ["order"] = order };
        if (!string.IsNullOrEmpty(matcher))
            o["matcher"] = matcher;
        if (budgetMs is not null)
            o["budgetMs"] = budgetMs;
        if (!string.IsNullOrEmpty(failPolicy))
            o["failPolicy"] = failPolicy;
        if (impl is not null)
            o["impl"] = impl;
        if (!string.IsNullOrEmpty(implKind))
            o["implKind"] = implKind;
        if (scope is not null)
            o["scope"] = scope;
        return o.ToJsonString();
    }

    /// <exception cref="FormatException">A file of another shape.</exception>
    internal IReadOnlyList<WiredEntry> Wired(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        using var doc = Json(text, input.Path);
        return [.. Entries(input.Path, text, doc.RootElement)];
    }

    private IEnumerable<WiredEntry> Entries(string path, string text, JsonElement root)
    {
        if (!root.TryGetProperty("hooks", out var hooks))
            yield break; // wires no hook
        if (hooks.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{path}: 'hooks' is a {hooks.ValueKind}, not an object of events");
        var shape = setup.Options.Host ?? new HookHostShape();
        var cursor = 0;
        foreach (var ev in hooks.EnumerateObject())
        {
            if (ev.Value.ValueKind != JsonValueKind.Array)
                throw new FormatException(
                    $"{path}: hooks.{ev.Name} is a {ev.Value.ValueKind}, not an array of matcher groups");
            foreach (var group in ev.Value.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object)
                    throw new FormatException(
                        $"{path}: an entry of hooks.{ev.Name} is a {group.ValueKind}, not a matcher group");
                var matcher = Str(group, "matcher");
                if (!group.TryGetProperty("hooks", out var entries))
                    throw new FormatException($"{path}: a matcher group of hooks.{ev.Name} has no 'hooks'");
                if (entries.ValueKind != JsonValueKind.Array)
                    throw new FormatException(
                        $"{path}: a matcher group of hooks.{ev.Name} holds 'hooks' as a {entries.ValueKind}, not an array");
                foreach (var h in entries.EnumerateArray())
                {
                    if (h.ValueKind != JsonValueKind.Object)
                        throw new FormatException(
                            $"{path}: a hook of hooks.{ev.Name} is a {h.ValueKind}, not an object");
                    var raw = h.GetRawText();
                    var line = HarnessText.LineOfRaw(text, raw, ref cursor);
                    var command = Str(h, "command") ?? "";
                    var args = new List<string>();
                    if (h.TryGetProperty("args", out var a))
                    {
                        if (a.ValueKind != JsonValueKind.Array)
                            throw new FormatException(
                                $"{path}: line {line}: a hook of hooks.{ev.Name} holds 'args' as a {a.ValueKind}, not an array");
                        args.AddRange(a.EnumerateArray().Select(x =>
                            x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()));
                    }

                    var type = Str(h, "type");
                    var (ids, via, label) = WiredIds(command, args, shape);
                    if (via != Via.Host && command.Trim().Length > 0 && setup.Catalog.ForeignHookOf(ev.Name, command) is
                        { } foreign)
                    {
                        ids = [foreign]; // the manifest's foreign hook, wired by its command
                        if (via == Via.Shell)
                            via = Via.Foreign;
                    }

                    if (via == Via.Shell)
                    {
                        if (type is not null && type != "command")
                            label = type;
                        yield return new WiredEntry(ev.Name,
                            [Hook(ev.Name, $"{label}#{Hash(type, command, args, Str(h, "prompt"))}", label)], null,
                            command.Trim(), args, line, matcher, "shell");
                        continue;
                    }

                    var token = via == Via.Script ? ScriptTokenOf(command, args, shape) : null;
                    yield return new WiredEntry(ev.Name, [.. ids.Select(id => Hook(ev.Name, id, id))], token,
                        command.Trim(), args, line, matcher,
                        via switch { Via.Host => "host", Via.Script => "script", _ => "foreign" });
                }
            }
        }
    }

    private ParseResult Manifest(ParseInput input, string text, JsonElement root)
    {
        var file = HarnessText.FileOf(input);
        if (!root.TryGetProperty("hooks", out var hooks) || hooks.ValueKind != JsonValueKind.Array ||
            hooks.GetArrayLength() == 0)
            throw new FormatException($"{input.Path}: the manifest holds no hook (no 'hooks' array with entries)");
        var hits = new List<(NodeRef, NodeDraft, string, int?)>();
        var attrs = new List<NodeAttrDraft>();
        var attributed = new HashSet<NodeRef>();
        var next = new Dictionary<string, int>(StringComparer.Ordinal);
        root.TryGetProperty("groups", out var groups);
        var cursor = 0;
        foreach (var h in hooks.EnumerateArray())
        {
            var line = HarnessText.LineOfRaw(text, h.GetRawText(), ref cursor);
            if (h.ValueKind != JsonValueKind.Object || Str(h, "id") is not { Length: > 0 } id)
                throw new FormatException($"{input.Path}: line {line}: a hook of the manifest has no 'id'");
            var ev = Str(h, "event") ?? "unknown";
            var name = EventSuffix().Replace(id, "");
            var hook = Hook(ev, name, name);
            hits.Add((file, hook, EdgeKinds.Implements, line));
            if (Str(h, "script") is { Length: > 0 } script)
                hits.Add((hook.Ref, RunTarget(script, input.Path), EdgeKinds.Runs, line));
            if (!attributed.Add(hook.Ref))
                continue; // one row per hook node: its first entry
            // firing order: the event's hooks of earlier manifests, then this one's
            var order = next[ev] = next.TryGetValue(ev, out var n)
                ? n + 1
                : setup.Catalog.ManifestHookIds(ev, input.Path).Count + 1;
            var impl = Str(h, "impl");
            attrs.Add(new NodeAttrDraft(hook.Ref, PipelineAttr(ev, order, MatcherOf(groups, ev, h),
                    h.TryGetProperty("deadlineMs", out var d) && d.ValueKind == JsonValueKind.Number
                        ? JsonNode.Parse(d.GetRawText())
                        : null,
                    Str(h, "failPolicy"), impl switch { "cs" or "jint" => "host", "js" => "script", _ => "command" },
                    impl),
                line));
        }

        return HarnessText.Collect(hits) with { Attrs = attrs };
    }

    /// <summary>The matcher of a manifest hook's group; null means every tool.</summary>
    private static string? MatcherOf(JsonElement groups, string ev, JsonElement hook)
    {
        return groups.ValueKind == JsonValueKind.Object && groups.TryGetProperty(ev, out var list) &&
               list.ValueKind == JsonValueKind.Array
               && hook.TryGetProperty("group", out var g) && g.ValueKind == JsonValueKind.Number &&
               g.TryGetInt32(out var i) && i >= 0 && i < list.GetArrayLength()
               && list[i].ValueKind == JsonValueKind.Object
            ? Str(list[i], "matcher")
            : null;
    }

    internal static IEnumerable<(string Event, string Id)> ManifestHooks(string text, string path)
    {
        using var doc = Json(text, path);
        if (!doc.RootElement.TryGetProperty("hooks", out var hooks) || hooks.ValueKind != JsonValueKind.Array)
            return [];
        return
        [
            .. hooks.EnumerateArray().Where(h => h.ValueKind == JsonValueKind.Object && Str(h, "id") is { Length: > 0 })
                .Select(h => (Str(h, "event") ?? "unknown", EventSuffix().Replace(Str(h, "id")!, "")))
        ];
    }

    private static NodeDraft Hook(string ev, string id, string label)
    {
        return new NodeDraft(new NodeRef(NodeKinds.Hook, $"{ev}:{id}"), label);
    }

    private static string? Str(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>Hashes values, never JSON text, so reformatting keeps the key.</summary>
    private static string Hash(string? type, string command, List<string> args, string? prompt)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0',
            new[] { type ?? "", command.Trim(), prompt ?? "" }.Concat(args)))))[..8];
    }

    /// <summary>The script a hook runs, else an unresolved node keyed by the token as stated.</summary>
    private NodeDraft RunTarget(string token, string from)
    {
        return HarnessText.Resolve(token, from, setup.Options, setup.Catalog) is { } file
            ? HarnessText.Script(file)
            : HarnessText.Script(HarnessText.Stated(token, setup.Options), true);
    }

    internal static IEnumerable<(string Event, string Id, string Command)> ForeignHooks(string text, string path)
    {
        using var doc = Json(text, path);
        if (!doc.RootElement.TryGetProperty("hooks", out var hooks) || hooks.ValueKind != JsonValueKind.Array)
            return [];
        var result = new List<(string, string, string)>();
        foreach (var h in hooks.EnumerateArray())
            if (h.ValueKind == JsonValueKind.Object && Str(h, "impl") == "foreign" && Str(h, "id") is { Length: > 0 } id
                && h.TryGetProperty("raw", out var raw) && raw.ValueKind == JsonValueKind.Object &&
                Str(raw, "command") is { } command
                && command.Trim().Length > 0)
                result.Add((Str(h, "event") ?? "unknown", EventSuffix().Replace(id, ""), command.Trim()));
        return result;
    }

    private static (IReadOnlyList<string> Ids, Via Via, string Label) WiredIds(string command, List<string> args,
        HookHostShape shape)
    {
        var ids = new List<string>();
        var run = shape.Run is null ? -1 : args.IndexOf(shape.Run);
        if (run >= 0 && run + 1 < args.Count)
            ids.Add(args[run + 1]);
        if (shape.Event is not null && shape.Member is not null && args.Contains(shape.Event))
            for (var i = 0; i + 1 < args.Count; i++)
                if (args[i] == shape.Member)
                    ids.Add(args[i + 1]);
        if (ids.Count > 0)
            return (ids, Via.Host, "");
        var text = string.Join(' ', new[] { command }.Concat(args));
        var scripts = ScriptName().Matches(text).Select(m => m.Groups[1].Value).Where(n => !Wrapped(n, shape)).ToList();
        if (scripts.Count > 0)
            return ([scripts[^1]], Via.Script, scripts[^1]);
        var exe = command.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            ?.Split('/', '\\')[^1] ?? "";
        var host = shape.Exe is not null && (string.Equals(exe, shape.Exe, StringComparison.OrdinalIgnoreCase)
                                             || string.Equals(exe, shape.Exe + ".exe",
                                                 StringComparison.OrdinalIgnoreCase));
        return ([], Via.Shell,
            exe.Length > 0 && !ShellExecutable().IsMatch(exe) && !host && exe != "if" ? exe : "inline shell command");
    }

    private static bool Wrapped(string name, HookHostShape shape)
    {
        return shape.Wrappers?.Any(w => name.StartsWith(w, StringComparison.Ordinal)) == true;
    }

    /// <summary>The last script token of the command line that is no wrapper.</summary>
    private static string? ScriptTokenOf(string command, List<string> args, HookHostShape shape)
    {
        return ScriptToken().Matches(string.Join(' ',
                new[] { command }.Concat(args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a))))
            .Select(m => m.Groups["t"].Value)
            .Where(s => shape.Wrappers?.Any(w => s.Contains(w, StringComparison.Ordinal)) != true).LastOrDefault();
    }

    /// <summary>One hook entry of a settings file, shared with hook-wiring so both key a hook alike.</summary>
    internal sealed record WiredEntry(
        string Event,
        IReadOnlyList<NodeDraft> Hooks,
        string? ScriptToken,
        string Command,
        IReadOnlyList<string> Args,
        int? Line,
        string? Matcher,
        string Impl);

    private enum Via
    {
        Host,
        Script,
        Shell,
        Foreign
    }
}
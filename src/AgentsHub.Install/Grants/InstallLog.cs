using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     <c>&lt;DataDir&gt;\install-log.json</c>, every grant the installer made: a <c>version</c> and a <c>grants</c> array,
///     written back atomically. The file goes when its last row goes.
/// </summary>
public sealed class InstallLog
{
    public const string FileName = "install-log.json";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly IFiles _files;
    private readonly List<GrantRow> _rows;

    private InstallLog(IFiles files, string path, List<GrantRow> rows)
    {
        _files = files;
        Path = path;
        _rows = rows;
    }

    public string Path { get; }

    public IReadOnlyList<GrantRow> Rows => _rows;

    /// <summary>Empty when there is no file. A file that is no log throws, so it is never overwritten.</summary>
    public static InstallLog Read(IFiles files, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Stat(path) is null)
            return new InstallLog(files, path, []);
        var root = JsonNode.Parse(files.Read(path)) as JsonObject
                   ?? throw new InvalidDataException($"{path} is not an install log (no JSON object)");
        if (root["grants"] is not JsonArray grants)
            throw new InvalidDataException($"{path} is not an install log (no grants array)");
        List<GrantRow> rows =
            [.. grants.Select(item => new GrantRow(item as JsonObject ?? throw new InvalidDataException($"{path}: a grant row is not an object")))];
        // detached, so a row can join the array a save builds
        grants.Clear();
        return new InstallLog(files, path, rows);
    }

    public void Add(GrantRow row)
    {
        _rows.Add(row);
    }

    public void Remove(GrantRow row)
    {
        _rows.Remove(row);
    }

    public void Save()
    {
        if (_rows.Count == 0)
        {
            if (_files.Stat(Path) is not null)
                _files.Delete(Path);
            return;
        }

        var grants = new JsonArray([.. _rows.Select(JsonNode? (r) => r.Node)]);
        var root = new JsonObject { ["version"] = 1, ["grants"] = grants };
        _files.WriteAtomic(Path, Encoding.UTF8.GetBytes(root.ToJsonString(Indented)));
        grants.Clear();
    }
}

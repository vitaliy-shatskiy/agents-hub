using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>
///     A line of a directory's <c>MEMORY.md</c> (<c>mem_IndexLine</c>), kept so the generated index has the same
///     lines (D93).
/// </summary>
[LogEntity("index-line")]
public sealed class IndexLine : ILogged, IOrgScoped
{
    public long DirectoryId { get; set; }
    public int Ordinal { get; set; }

    /// <summary>The line exactly as read, without its line ending.</summary>
    public string Raw { get; set; } = "";

    /// <summary>
    ///     The index file holding the line: empty for the directory's <c>MEMORY.md</c>, else a
    ///     <see cref="NestedIndex.Name" />.
    /// </summary>
    public string IndexName { get; set; } = "";

    /// <summary>JSON list of the card file names the line points to (a line can group several).</summary>
    public string Files { get; set; } = "[]";

    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
using AgentsHub.Memory.Cards;
using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>An <c>INDEX.md</c> below a directory's root, in the <c>MEMORY.md</c> format. Kept to render back as read; the hub never writes it.</summary>
[LogEntity("nested-index")]
public sealed class NestedIndex : ILogged, IOrgScoped
{
    public long DirectoryId { get; set; }

    /// <summary>
    ///     The file's name relative to the directory, with <c>/</c> separators (<c>kit/INDEX.md</c>); unique per
    ///     directory.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>The file's path with every link resolved: one file shown by several directories has one real path.</summary>
    public string RealPath { get; set; } = "";

    public LineEnding LineEnding { get; set; }
    public bool HasBom { get; set; }
    public bool EndsWithNewline { get; set; }

    /// <summary>The directory's listing proved the file gone; its lines went with it. A file that comes back revives the row.</summary>
    public bool IsRemoved { get; set; }

    public long Id { get; set; }

    public long Revision { get; set; }

    /// <summary>The directory's organisation; each line carries its own.</summary>
    public long OrgId { get; set; }
}
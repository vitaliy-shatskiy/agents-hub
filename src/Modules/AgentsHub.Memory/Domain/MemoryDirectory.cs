using AgentsHub.Memory.Cards;
using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>A memory directory as Claude Code sees it (<c>mem_Directory</c>). Several may resolve to one real directory through junctions (D100).</summary>
[LogEntity("memory-dir")]
public sealed class MemoryDirectory : ILogged, IOrgScoped
{
    /// <summary>The UBT project whose sessions read this directory; null when none is known.</summary>
    public long? ProjectId { get; set; }

    /// <summary>The path as configured, full, without a trailing separator; unique, case-insensitive.</summary>
    public string Path { get; set; } = "";

    /// <summary>The path after resolving every junction or symbolic link on it.</summary>
    public string RealPath { get; set; } = "";

    public bool HasIndex { get; set; }

    /// <summary>As last read, so the index is written back with the same bytes (D93).</summary>
    public LineEnding IndexLineEnding { get; set; }

    public bool IndexHasBom { get; set; }

    public bool IndexEndsWithNewline { get; set; }

    public DirectoryState State { get; set; }
    public DateTimeOffset? FlippedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
using System.Diagnostics.CodeAnalysis;

namespace AgentsHub.Ubt.Domain;

/// <summary>The passage vector of a task's title and description, for the duplicate check of an agent's add. Derived, so not in the change log.</summary>
public sealed class TaskEmbedding
{
    public long TaskId { get; set; }

    /// <summary>The embedding model's name and version; a model change re-embeds every live task.</summary>
    public string Model { get; set; } = "";

    /// <summary>0 with an empty <see cref="Vector"/>: the model could not embed the text.</summary>
    public int Dimensions { get; set; }

    /// <summary>float32 little-endian, <see cref="Dimensions" /> values.</summary>
    [SuppressMessage("Performance", "CA1819", Justification = "an EF Core BLOB column maps to byte[]")]
    public byte[] Vector { get; set; } = [];

    /// <summary>SHA-256 of the embedded text; a different hash means it is embedded again.</summary>
    public string TextHash { get; set; } = "";

    public DateTimeOffset EmbeddedAt { get; set; }
}
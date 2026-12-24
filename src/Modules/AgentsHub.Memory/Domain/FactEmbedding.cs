using System.Diagnostics.CodeAnalysis;

namespace AgentsHub.Memory.Domain;

/// <summary>A fact's vector (<c>mem_FactEmbedding</c>, D70, D97): derived, so not in the change log.</summary>
public sealed class FactEmbedding
{
    public long FactId { get; set; }

    /// <summary>The embedding model's name and version; a model change re-embeds every fact.</summary>
    public string Model { get; set; } = "";

    public int Dimensions { get; set; }

    /// <summary>float32 little-endian, <see cref="Dimensions" /> values.</summary>
    [SuppressMessage("Performance", "CA1819", Justification = "an EF Core BLOB column maps to byte[]")]
    public byte[] Vector { get; set; } = [];

    /// <summary>SHA-256 of the text embedded; a different hash means the fact changed and is embedded again.</summary>
    public string TextHash { get; set; } = "";

    public DateTimeOffset EmbeddedAt { get; set; }
}
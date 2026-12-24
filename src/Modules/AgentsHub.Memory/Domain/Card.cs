using AgentsHub.Memory.Cards;
using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>A memory card file (<c>mem_Card</c>), identified by its real path (D100).</summary>
/// <remarks>
/// Its facts are tied by <see cref="CardFact"/>; everything else needed to write the file back byte for byte is <see cref="BodyPlan"/>.
/// A card holding a work-class fact is work-class itself.
/// </remarks>
[LogEntity("card")]
public sealed class Card : ILogged, IOrgScoped
{
    /// <summary>
    /// The class actually read, while <c>OrgId</c> is stricter only because an input of the class decision was unread; null otherwise.
    /// A rescan that reads everything lowers the card to it.
    /// </summary>
    public long? HeldFromOrgId { get; set; }

    /// <summary>The file's real path (every junction resolved); unique, case-insensitive.</summary>
    public string RealPath { get; set; } = "";

    /// <summary>
    ///     The frontmatter <c>name</c> (kebab-case slug) the <c>[[slug]]</c> links use; the file name without extension
    ///     when absent.
    /// </summary>
    public string Slug { get; set; } = "";

    public string? Description { get; set; }

    /// <summary>The frontmatter <c>metadata.type</c>; null when absent or unknown (the facts are then <see cref="FactType.Reference"/>).</summary>
    public FactType? Type { get; set; }

    /// <summary>The frontmatter block exactly as read, delimiters included; null for a card without frontmatter.</summary>
    public string? FrontmatterRaw { get; set; }

    /// <summary>
    /// JSON of the segments and fact layouts, keyed by <see cref="CardFact.Ordinal"/>, not fact id, so a supersede or merge keeps it valid.
    /// Ordinals are never reused.
    /// </summary>
    public string BodyPlan { get; set; } = "[]";

    public LineEnding LineEnding { get; set; }
    public bool HasBom { get; set; }
    public bool EndsWithNewline { get; set; }

    /// <summary>Lower-hex SHA-256 of the file's bytes when last read.</summary>
    public string ContentHash { get; set; } = "";

    /// <summary>An archived card: its facts are imported closed (D94).</summary>
    public bool IsArchived { get; set; }

    public DateTimeOffset ImportedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
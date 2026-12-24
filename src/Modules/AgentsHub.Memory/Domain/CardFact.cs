using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>
///     A fact shown in a card (<c>mem_CardFact</c>): one fact merged from several cards is shown in each of them
///     (D96).
/// </summary>
[LogEntity("card-fact")]
public sealed class CardFact : ILogged, IOrgScoped
{
    public long CardId { get; set; }
    public long FactId { get; set; }

    /// <summary>The fact's position among the card's facts, from 0.</summary>
    public int Ordinal { get; set; }

    /// <summary>This card's own wording when it differs from the fact's text (D96), so it round-trips byte for byte. Cleared on supersede.</summary>
    public string? TextVariant { get; set; }

    /// <summary>This card's own wording of the why field, as <see cref="TextVariant" />.</summary>
    public string? WhyVariant { get; set; }

    /// <summary>This card's own wording of the how-to-apply field, as <see cref="TextVariant" />.</summary>
    public string? HowVariant { get; set; }

    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
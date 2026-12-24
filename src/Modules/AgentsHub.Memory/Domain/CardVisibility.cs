using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>
///     A directory that shows a card (<c>mem_CardVisibility</c>): one card, every directory that reaches its real
///     file (D100).
/// </summary>
[LogEntity("card-dir")]
public sealed class CardVisibility : ILogged, IOrgScoped
{
    public long CardId { get; set; }
    public long DirectoryId { get; set; }

    public string FileName { get; set; } = "";

    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
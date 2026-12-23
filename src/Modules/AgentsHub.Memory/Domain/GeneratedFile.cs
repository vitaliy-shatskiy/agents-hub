using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>The content the hub last wrote to, or took in from, a card file it owns (<c>mem_GeneratedFile</c>).</summary>
/// <remarks><c>ContentHash</c> is set only when the hub renders the content byte for byte; otherwise the file is never written over.</remarks>
[LogEntity("generated-file")]
public sealed class GeneratedFile : ILogged, IOrgScoped
{
    public string Path { get; set; } = "";
    public long? CardId { get; set; }
    public long? DirectoryId { get; set; }
    public string ContentHash { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTimeOffset GeneratedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
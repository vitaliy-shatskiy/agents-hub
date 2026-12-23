using AgentsHub.Storage;

namespace AgentsHub.Graph.Domain;

/// <summary>A graph node: kind and natural key, unique together.</summary>
[LogEntity("graph-node")]
public sealed class GraphNode : ILogged, IOrgScoped
{
    public string Kind { get; set; } = "";

    /// <summary>
    ///     A full path, a display id, &lt;repo path&gt;@&lt;hash&gt; for a commit, or a slug for a card reference.
    /// </summary>
    public string Key { get; set; } = "";

    public string Label { get; set; } = "";

    /// <summary>File SHA-256, commit or content hash; null for a node without a source (D95).</summary>
    public string? Fingerprint { get; set; }

    public DateTimeOffset? FingerprintAt { get; set; }

    /// <summary>A reference nothing answers (a dangling [[slug]], D94), never matched by similarity.</summary>
    public bool IsUnresolved { get; set; }

    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }

    /// <summary>Unknown means the work organisation.</summary>
    public long OrgId { get; set; }
}
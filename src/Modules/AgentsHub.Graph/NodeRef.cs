namespace AgentsHub.Graph;

public readonly record struct NodeRef(string Kind, string Key)
{
    public override string ToString()
    {
        return $"{Kind}:{Key}";
    }
}

/// <summary>
///     A node a parser saw. A label equal to the key and a null IsUnresolved are no opinion and overwrite nothing.
/// </summary>
public sealed record NodeDraft(NodeRef Ref, string Label, bool? IsUnresolved = null);

/// <summary>
/// An edge a parser saw; Line is 1-based, Attrs a JSON object or null. Identity is (From, Kind, To): the parser
/// merges repeats, and the store refuses a slot whose drafts of one edge disagree.
/// </summary>
public sealed record EdgeDraft(
    NodeRef From,
    string Kind,
    NodeRef To,
    double Confidence = 1,
    int? Line = null,
    string? Attrs = null);

/// <summary>A node's attributes as one parser states them, one per node in a slot.</summary>
public sealed record NodeAttrDraft(NodeRef Node, string Json, int? Line = null);

public sealed record NodeView(long Id, NodeRef Ref, string Label, long OrgId, string? Fingerprint, bool IsUnresolved);

public enum WalkDirection
{
    Both,
    Out,
    In
}

/// <summary>
/// A neighbour by its shortest walk. Path lists each step as kind&gt; or &lt;kind; Origin and SourcePath are the
/// last edge's.
/// </summary>
public sealed record NeighborView(
    NodeView Node,
    int Hops,
    IReadOnlyList<string> Path,
    string Origin,
    string? SourcePath);

/// <summary>A live edge into a node, with the fingerprint its target had when last seen.</summary>
public sealed record CitingEdge(
    long EdgeId,
    NodeView From,
    NodeView To,
    string Kind,
    string Origin,
    string? SourcePath,
    string? FingerprintSeen);
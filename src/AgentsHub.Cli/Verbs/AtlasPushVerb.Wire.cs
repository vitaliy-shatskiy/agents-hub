using System.Globalization;
using AgentsHub.Atlas;
using AgentsHub.Contracts;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Cli.Verbs;

// The wire side of atlas push: encoding, the size cap and the format check.
public static partial class AtlasPushVerb
{
    /// <summary>A request's size in percent of one push's cap, rounded up so a byte over 70 % never reads "70".</summary>
    public static string ShareOfCap(int size)
    {
        return (Math.Ceiling(size * 1000.0 / AtlasPushLimits.MaxRequestBytes) / 10).ToString("0.0",
            CultureInfo.InvariantCulture);
    }

    /// <summary>Why <paramref name="request" /> is over one push's cap; null when it is not.</summary>
    public static string? OverCap(AtlasPushRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var size = request.CalculateSize();
        return size <= AtlasPushLimits.MaxRequestBytes
            ? null
            : string.Create(CultureInfo.InvariantCulture,
                $"the Atlas snapshot is {size} bytes, over the {AtlasPushLimits.MaxRequestBytes} byte cap of one push: name fewer trees in the landscape configuration");
    }

    /// <summary>
    ///     Why this snapshot is not sent: a hub with a lower <see cref="AtlasPushLimits.Format" /> would silently drop the
    ///     node and edge attributes. Null when the hub takes this format or there are none to drop.
    /// </summary>
    public static string? HubTooOld(AtlasSnapshot snapshot, AtlasPushReply plan)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Format >= AtlasPushLimits.Format ||
               !snapshot.Slots.Any(s => s.Attrs is { Count: > 0 } || s.Edges.Any(e => e.Attrs is not null))
            ? null
            : string.Create(CultureInfo.InvariantCulture,
                $"the hub takes Atlas push format {plan.Format}, this aghub sends {AtlasPushLimits.Format} (node and edge attributes): the hub would drop them; update the hub to this aghub's build and push again; nothing was sent");
    }

    /// <summary>
    ///     The snapshot on the wire: each string once, named by index. Slots of hub-only origins
    ///     (<see cref="AtlasIngest.HubOrigins" />) are left out.
    /// </summary>
    public static AtlasPushRequest Encode(AtlasSnapshot snapshot, Envelope envelope, string harnessOrg, bool write)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var request = new AtlasPushRequest
        { Envelope = envelope, HarnessOrg = harnessOrg, Write = write, Format = AtlasPushLimits.Format };
        var strings = new StringTable(request);
        foreach (var tree in snapshot.Trees)
            request.Trees.Add(strings.Tree(tree));
        foreach (var tree in snapshot.Kept ?? [])
            request.Kept.Add(strings.Tree(tree));
        foreach (var slot in snapshot.Slots.Where(s =>
                     !AtlasIngest.HubOrigins.Contains(s.Origin, StringComparer.Ordinal)))
            request.Slots.Add(strings.Slot(slot));

        return request;
    }

    /// <summary>Adds each string to the request once and answers its index.</summary>
    private sealed class StringTable(AtlasPushRequest request)
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        public int Of(string s)
        {
            if (!_index.TryGetValue(s, out var i))
            {
                i = request.Strings.Count;
                request.Strings.Add(s);
                _index[s] = i;
            }

            return i;
        }

        public AtlasPushTree Tree(IndexRoot tree)
        {
            return new AtlasPushTree { Path = Of(PathKeys.Canonical(tree.Path) ?? tree.Path), OrgId = tree.OrgId };
        }

        public AtlasPushSlot Slot(AtlasSlot slot)
        {
            var wire = new AtlasPushSlot
            {
                OrgId = slot.OrgId, Origin = Of(slot.Origin), SourcePath = Of(slot.SourcePath),
                Keep = slot.Keep
            };
            foreach (var e in slot.Edges)
            {
                var edge = new AtlasPushEdge
                {
                    FromKind = Of(e.From.Kind), FromKey = Of(e.From.Key), Kind = Of(e.Kind),
                    ToKind = Of(e.To.Kind), ToKey = Of(e.To.Key), Line = e.Line ?? 0
                };
                if (e.Confidence is not 1)
                    edge.Confidence = e.Confidence;
                if (e.Attrs is not null)
                    edge.Attrs = Of(e.Attrs);
                wire.Edges.Add(edge);
            }

            foreach (var n in slot.Nodes)
            {
                var node = new AtlasPushNode
                { Kind = Of(n.Ref.Kind), Key = Of(n.Ref.Key), Label = Of(n.Label) };
                if (n.IsUnresolved is { } unresolved)
                    node.Unresolved = unresolved;
                wire.Nodes.Add(node);
            }

            wire.Attrs.AddRange((slot.Attrs ?? []).Select(a => new AtlasPushAttr
            {
                Kind = Of(a.Node.Kind), Key = Of(a.Node.Key), Json = Of(a.Json),
                Line = a.Line ?? 0
            }));
            return wire;
        }
    }
}

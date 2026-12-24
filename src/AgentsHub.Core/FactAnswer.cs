using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core.Graphql;
using AgentsHub.Memory;
using AgentsHub.Ubt;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary>
///     A fact as the pipe answers it to one caller's scope, through the site's one scope rule (<see cref="SiteScopes" />):
///     any card, file or repository the scope does not see is redacted or left out.
/// </summary>
internal sealed class FactAnswer
{
    /// <summary>The source kind of a fact cut from a card: its ref is the card's path.</summary>
    private const string CardSource = "card";

    private readonly IReadOnlyDictionary<long, string> _orgs;
    private readonly IReadOnlyDictionary<long, string> _projects;
    private readonly SiteScopes _site;

    private FactAnswer(SiteScopes site, IReadOnlyDictionary<long, string> orgs,
        IReadOnlyDictionary<long, string> projects)
    {
        (_site, _orgs, _projects) = (site, orgs, projects);
    }

    /// <summary>The answer for <paramref name="scope" />'s caller.</summary>
    /// <remarks>A scope that cannot be read fails the call: no fact goes out unredacted.</remarks>
    public static async Task<FactAnswer> ForAsync(OrgScope scope, IUbtService ubt, IServiceProvider services,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        // one snapshot of organisations and projects for names and scope alike
        var known = new TaskScopes(ubt);
        var orgs = await known.OrgsAsync(ct).ConfigureAwait(false);
        var projects = await known.ProjectsAsync(ct).ConfigureAwait(false);
        var site = await SiteScopes.LoadAsync(FactScope.Of(scope), services, known, ct).ConfigureAwait(false);
        return new FactAnswer(site, orgs.ToDictionary(o => o.Id, o => o.Name),
            projects.ToDictionary(p => p.Id, p => p.Key));
    }

    public Wire.FactInfo Of(FactView f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var w = new Wire.FactInfo
        {
            Id = f.Id, DisplayId = f.DisplayId, Type = MemoryGrpcService.TypeName(f.Type), Kind = f.Kind ?? "",
            Text = f.Text, Why = f.Why ?? "", HowToApply = f.HowToApply ?? "",
            ValidFrom = f.ValidFrom.ToUnixTimeMilliseconds(), SourceKind = f.SourceKind,
            SourceRef = (string.Equals(f.SourceKind, CardSource, StringComparison.Ordinal)
                ? _site.PathOf(f.SourceRef)
                : f.SourceRef) ?? "",
            CheckId = f.CheckId ?? "",
            CheckArgs = CheckArgs(f.CheckArgs), IsStale = f.IsStale, StaleReason = _site.ReasonText(f.StaleReason) ?? "",
            Revision = f.Revision,
            Org = _orgs.GetValueOrDefault(f.OrgId, f.OrgId.ToString(CultureInfo.InvariantCulture)),
            ProjectKey = f.ProjectId is { } p ? _projects.GetValueOrDefault(p, "") : "",
            RetireReason = f.RetireReason ?? "",
            TriggerTool = f.TriggerTool ?? "", TriggerMatch = f.TriggerMatch ?? "",
            TriggerSubagents = f.TriggerSubagents, SourceChanged = f.SourceChanged ?? ""
        };
        if (f.ValidTo is { } validTo)
            w.ValidTo = validTo.ToUnixTimeMilliseconds();
        if (f.SupersedesId is { } supersedes)
            w.SupersedesId = supersedes;
        if (f.VerifiedAt is { } verified)
            w.VerifiedAt = verified.ToUnixTimeMilliseconds();
        if (f.MergedIntoId is { } merged)
            w.MergedIntoId = merged;
        if (f.ExpiresAt is { } expires)
            w.ExpiresAt = expires.ToUnixTimeMilliseconds();
        if (f.AgedSince is { } aged)
            w.AgedSince = aged.ToUnixTimeMilliseconds();
        w.Cards.Add(f.Cards.Where(c => _site.PathOf(c) is not null));
        return w;
    }

    /// <summary>The check's arguments with every unseen path redacted; arguments that are no JSON are not echoed.</summary>
    private string CheckArgs(string? args)
    {
        if (string.IsNullOrEmpty(args))
            return "";
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(args);
        }
        catch (JsonException)
        {
            return SiteScopes.Redacted;
        }

        if (Hidden(node))
            return SiteScopes.Redacted;
        return node is not null && Redact(node) ? node.ToJsonString() : args;
    }

    /// <summary>Replaces each hidden place under <paramref name="node" />; true when one was.</summary>
    private bool Redact(JsonNode? node)
    {
        var redacted = false;
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                    if (Hidden(o[key]))
                        (o[key], redacted) = (SiteScopes.Redacted, true);
                    else
                        redacted |= Redact(o[key]);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                    if (Hidden(a[i]))
                        (a[i], redacted) = (SiteScopes.Redacted, true);
                    else
                        redacted |= Redact(a[i]);
                break;
        }

        return redacted;
    }

    private bool Hidden(JsonNode? value)
    {
        return value is JsonValue v && v.TryGetValue<string>(out var text) && Path.IsPathRooted(text) &&
               _site.PathOf(text) is null;
    }
}

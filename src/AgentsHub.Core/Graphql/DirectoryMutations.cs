using System.Security.Claims;
using AgentsHub.Memory;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Subscriptions;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The memory directories' writes (D112, D126): import, switch, switch back and fact merge, each behind a fresh
///     passkey for that action on that target. Ids resolve to stored paths first (unknown: <c>NOT_FOUND</c>, no grant
///     spent). A later refusal leaves the grant spent and nothing changed, so <c>checkSwitch</c> says so beforehand. The
///     writes run on the hub's stopping token: a closed tab does not stop them.
/// </summary>
[ExtendObjectType(OperationTypeNames.Mutation)]
public sealed class DirectoryMutations
{
    public const int Steps = 4;

    /// <summary>The steps' message keys, by <see cref="FlipStep" />.</summary>
    public static string StepName(FlipStep step)
    {
        return step switch
        {
            FlipStep.Compare => "compare byte for byte",
            FlipStep.Hold => "keep the originals in the hub",
            FlipStep.MarkOwned => "mark the directory hub-owned",
            _ => "write the generated files"
        };
    }

    /// <summary>Whether the switch or switch back would run now. The switch probe writes temporary files, hence a mutation.</summary>
    public async Task<SwitchCheck> CheckSwitchAsync([ID("MemoryDirectory")] string id, bool back,
        IResolverContext context, CancellationToken ct)
    {
        var directories = MemoryReads.Service<IMemoryDirectories>(context.Services);
        var (key, path) = await StoredAsync(id, context, ct).ConfigureAwait(false);
        var readiness = back
            ? await directories.UnflipReadinessAsync(path, ct).ConfigureAwait(false)
            : await directories.FlipReadinessAsync(path, ct).ConfigureAwait(false);
        var rows = await DirectoryRows.ReadAsync(context, ct).ConfigureAwait(false);
        var row = rows.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.Ordinal));
        // a personal directory still in the shadow phase: rows of a personal organisation only (a root naming no known organisation is none)
        var personal = (await TaskScopes.Of(context).OrgsAsync(ct).ConfigureAwait(false))
            .Where(o => o.DataClass == DataClass.Personal)
            .Select(o => o.Id).ToHashSet();
        var workBeforePersonal = !back && row is { Work: true } &&
                                 rows.Any(r => personal.Contains(r.OrgId) && r.State == SiteDirectoryState.Shadow);
        return new SwitchCheck(key, readiness.Ready, readiness.Reasons, readiness.CardFiles, readiness.CardFileCount,
            workBeforePersonal);
    }

    public async Task<ImportResult> ImportDirectoryAsync([ID("MemoryDirectory")] string id, string grant,
        ClaimsPrincipal user, [Service] ISiteChangeContext site,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var (key, path) = await StoredAsync(id, context, ct).ConfigureAwait(false);
        var report = await actions.ImportAsync(Proof(grant, user), [path], false, site.Current, Stopping(context))
            .ConfigureAwait(false);
        MemoryRequest.Written(context);
        return new ImportResult(await RowAsync(key, context, ct).ConfigureAwait(false), report.Cards, report.Facts,
            report.SourceLines, report.LinesLanded,
            [.. report.Unreadable.Select(u => $"{u.Path}: {u.Reason}")]);
    }

    /// <summary>The switch (D92, D146): each step is published to <c>directorySwitch</c>; the answer comes after the write pass.</summary>
    public async Task<MemoryDirectoryNode> SwitchDirectoryAsync([ID("MemoryDirectory")] string id, string grant,
        ClaimsPrincipal user,
        [Service] ISiteChangeContext site, [Service] ITopicEventSender sender, [Service] SwitchProgress progress,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(progress);
        var actions = Actions(context);
        var (key, path) = await StoredAsync(id, context, ct, true).ConfigureAwait(false);
        var topic = SwitchProgress.Topic(key);
        // the steps go out in order: each send after the one before
        var sent = Task.CompletedTask;

        void Publish(SwitchStep step)
        {
            progress.Set(key, step);
            var before = sent;
            sent = SendAfterAsync(before, sender, topic, step);
        }

        var proof = Proof(grant, user);
        var last = 0;
        try
        {
            await actions.SwitchAsync(proof, path, site.Current, step =>
            {
                last = (int)step;
                Publish(new SwitchStep(key, last, Steps, StepName(step), false, null));
            }, Stopping(context)).ConfigureAwait(false);
            Publish(new SwitchStep(key, Steps, Steps, StepName(FlipStep.Write), true, null));
        }
        catch (Exception ex) when (last > 0)
        {
            // every switch that started ends with one final step; the error text is the hub's refusal message, else no exception detail
            Publish(new SwitchStep(key, last, Steps, StepName((FlipStep)last), false,
                ex is RefusedException or OperationCanceledException
                    ? ex.Message
                    : "the switch stopped: see the hub's log"));
            throw;
        }
        finally
        {
            await sent.ConfigureAwait(false);
            // only the steps this call published: a call refused before its first step leaves a running switch's current step alone
            if (last > 0)
                progress.End(key);
            MemoryRequest.Written(context);
        }

        return await RowAsync(key, context, ct).ConfigureAwait(false);
    }

    public async Task<MemoryDirectoryNode> SwitchBackDirectoryAsync([ID("MemoryDirectory")] string id, string grant,
        ClaimsPrincipal user,
        [Service] ISiteChangeContext site, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        var actions = Actions(context);
        var (key, path) = await StoredAsync(id, context, ct, true).ConfigureAwait(false);
        await actions.SwitchBackAsync(Proof(grant, user), path, site.Current, Stopping(context)).ConfigureAwait(false);
        MemoryRequest.Written(context);
        return await RowAsync(key, context, ct).ConfigureAwait(false);
    }

    /// <summary>Merges a similar pair (D96) behind a fresh passkey for the pair's merge subject; the older fact is kept.</summary>
    public async Task<FactNode> MergeFactsAsync([ID("Fact")] string a, [ID("Fact")] string b, string grant,
        ClaimsPrincipal user,
        [Service] ISiteChangeContext site, FactRowLoader rows, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(rows);
        var actions = Actions(context);
        var memory = MemoryReads.Memory(context);
        var (ra, rb) = (FactRef.Parse(a), FactRef.Parse(b));
        // the proof is checked, not used, first: without it nothing of the pair is told (architecture 8.1, V4), and a refused pair spends no grant
        var proof = Proof(grant, user);
        actions.CheckMergeProof(proof, ra, rb);
        if (ra.Id == rb.Id)
            throw new RefusedException($"{ra} cannot be merged into itself");
        var (fa, fb) = (await memory.GetFactAsync(ra, ct).ConfigureAwait(false),
            await memory.GetFactAsync(rb, ct).ConfigureAwait(false));
        if (fa.ValidTo is not null || fb.ValidTo is not null)
            throw new RefusedException($"{(fa.ValidTo is not null ? ra : rb)} is retired: only live facts merge");
        if (fa.OrgId != fb.OrgId || fa.Type != fb.Type || fa.ProjectId != fb.ProjectId)
            throw new RefusedException(
                $"{ra} and {rb} are not of one organisation, type and project: they do not merge");
        var kept = await actions.MergeAsync(proof, ra, rb, site.Current, Stopping(context)).ConfigureAwait(false);
        MemoryRequest.Written(context);
        // the fact that stands, bare: the write names no scope (architecture 8.1, V4)
        var own = kept.ProjectId is { } p ? FactScope.FromKey($"p:{p}") : FactScope.FromKey($"o:{kept.OrgId}");
        return (await MemoryShapes.FactAsync(rows, own, kept.Id, ct).ConfigureAwait(false) ??
                throw new NotFoundException($"{kept.DisplayId} does not exist")).Bare();
    }

    private static async Task SendAfterAsync(Task before, ITopicEventSender sender, string topic, SwitchStep step)
    {
        await before.ConfigureAwait(false);
        await sender.SendAsync(topic, step, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The directory an id names and the path to act on: the hub directory's stored path, else the configured root's.</summary>
    /// <param name="imported">
    ///     The action needs the hub's directory (a switch, a switch back): a configured root never imported
    ///     is refused.
    /// </param>
    /// <exception cref="NotFoundException">Neither: no grant is spent.</exception>
    /// <exception cref="RefusedException">Not imported, when <paramref name="imported" />: no grant is spent.</exception>
    private static async Task<(string Key, string Path)> StoredAsync(string id, IResolverContext context,
        CancellationToken ct, bool imported = false)
    {
        ArgumentNullException.ThrowIfNull(id);
        var actions = Actions(context);
        var path = await actions.StoredPathAsync(id, ct).ConfigureAwait(false)
                   ?? throw new NotFoundException($"memory directory {id} is not a configured root or a hub directory");
        if (imported && !(await MemoryReads.Service<IMemoryDirectories>(context.Services).ListAsync(ct)
                    .ConfigureAwait(false))
                .Any(d => string.Equals(MemoryActions.DirectoryKey(d.Path), id, StringComparison.Ordinal)))
            throw new RefusedException($"memory directory {path} is not imported: import it first");
        return (id, path);
    }

    /// <summary>The one row of <paramref name="key" />, read past the list's cap.</summary>
    private static async Task<MemoryDirectoryNode> RowAsync(string key, IResolverContext context, CancellationToken ct)
    {
        return await DirectoryRows.ReadAsync(context, ct, key).ConfigureAwait(false) is [var row, ..]
            ? new MemoryDirectoryNode(row)
            : throw new NotFoundException($"memory directory {key} is not a configured root or a hub directory");
    }

    /// <summary>The site's proof: the grant with the signed-in session (the cookie's claim), never one a request names.</summary>
    private static OwnerProof.StepUp Proof(string grant, ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new OwnerProof.StepUp(grant ?? "", SiteHosting.Session(user) ?? "");
    }

    private static CancellationToken Stopping(IResolverContext context)
    {
        return context.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
    }

    private static MemoryActions Actions(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return MemoryReads.Service<MemoryActions>(context.Services);
    }
}
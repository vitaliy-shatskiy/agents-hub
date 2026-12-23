using AgentsHub.Memory.Import;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory;

public sealed partial class MemoryService
{
    public async Task<FactTarget> AddTargetAsync(NewFact f, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        var why = Field(f.Why, "why");
        var how = Field(f.HowToApply, "how to apply");
        var (orgs, orgId) = await OrgOfAsync(f, why, how, ct).ConfigureAwait(false);
        var hash = FactNormalizer.Hash(f.Text, why, how);
        return await ReadAsync(async (db, c) =>
        {
            // the card's organisation wins a tie, as in AddFactAsync
            if (f.Card is { } cardRef)
                orgId = Strictest((await CardAsync(db, cardRef, c).ConfigureAwait(false)).OrgId, orgId, orgs);
            var twin = await db.Facts.Where(x => x.OrgId == orgId && x.ValidTo == null && x.NormalizedHash == hash)
                .OrderBy(x => x.Id).Select(x => (long?)x.Id).FirstOrDefaultAsync(c).ConfigureAwait(false);
            return new FactTarget(orgId, twin);
        }, ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<string>> LiveTextsAsync(long orgId, CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<string>>(async (db, c) =>
        [
            .. (await db.Facts.Where(x => x.OrgId == orgId && x.ValidTo == null)
                .Select(x => new { x.Text, x.Why, x.HowToApply })
                .ToListAsync(c).ConfigureAwait(false))
            .Select(x => FactEmbeddingStore.EmbeddingText(x.Text, x.Why, x.HowToApply))
        ], ct);
    }

    /// <summary>The organisation before the card is read: the named one, the project's when stricter, then the work-term check.</summary>
    private async Task<(IReadOnlyList<OrgView> Orgs, long OrgId)> OrgOfAsync(NewFact f, string? why, string? how,
        CancellationToken ct)
    {
        var orgs = await _ubt.OrgsAsync(ct).ConfigureAwait(false);
        if (orgs.All(o => o.Id != f.OrgId))
            throw new NotFoundException($"org {f.OrgId} does not exist");
        var orgId = f.OrgId;
        if (f.ProjectId is { } pid)
        {
            var project = (await _ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == pid)
                          ?? throw new NotFoundException($"project {pid} does not exist");
            orgId = Strictest(project.OrgId, orgId, orgs); // the project's organisation wins a tie
        }

        return (orgs, WorkClass(orgId, f.Text, why, how, orgs));
    }
}
using System.Text.Json;
using AgentsHub.Scheduling;
using AgentsHub.Storage;

namespace AgentsHub.Memory.Freshness;

/// <summary>Runs facts' registered checks (D95): a pass verifies and clears check reasons, a failure marks stale, a check that cannot run changes nothing.</summary>
public sealed class CheckService(IMemoryService memory, ICheckRegistry registry, TimeProvider time) : IFactChecks
{
    private const int Page = 200;

    public async Task<CheckOutcome> RunCheckAsync(FactRef fact, ChangeContext ctx, CancellationToken ct)
    {
        var view = await memory.GetFactAsync(fact, ct).ConfigureAwait(false);
        if (view.CheckId is null)
            throw new RefusedException($"{fact} has no check");
        if (view.ValidTo is not null)
            throw new RefusedException($"{fact} is retired");
        return await RunAsync(view, ctx, ct).ConfigureAwait(false);
    }

    public async Task<CheckRunCounts> RunDueAsync(TimeSpan olderThan, ChangeContext ctx, CancellationToken ct)
    {
        var due = time.GetUtcNow() - olderThan;
        var (ran, notRun) = (0, 0);
        for (long after = 0; ;)
        {
            var page = await memory
                .ListFactsAsync(new FactQuery(OrgScope.EveryOrganisation, Limit: Page, AfterId: after, HasCheck: true),
                    ct).ConfigureAwait(false);
            foreach (var f in page.Facts.Where(f => f.VerifiedAt is null || f.VerifiedAt < due))
                try
                {
                    if ((await RunAsync(f, ctx, ct).ConfigureAwait(false)).Ran)
                        ran++;
                    else
                        notRun++;
                }
                catch (RefusedException)
                {
                    // retired between the list and the mark: nothing to check any more
                }

            if (page.Remaining == 0 || page.Facts.Count == 0)
                return new CheckRunCounts(ran, notRun);
            after = page.Facts[^1].Id;
        }
    }

    private async Task<CheckOutcome> RunAsync(FactView fact, ChangeContext ctx, CancellationToken ct)
    {
        var check = registry.Find(fact.CheckId!);
        CheckOutcome outcome;
        if (check is null)
            outcome = CheckOutcome.DidNotRun($"check {fact.CheckId} is no longer registered");
        else
            try
            {
                outcome = await check.RunAsync(fact.CheckArgs, ct).ConfigureAwait(false);
            }
#pragma warning disable CA1031
            // a check that cannot run says nothing about the fact: no mark either way
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                outcome = CheckOutcome.DidNotRun($"could not run: {ex.Message}");
            }

        if (!outcome.Ran)
            return outcome;
        if (outcome.Holds)
            await memory.MarkCheckedAsync(fact.Id, time.GetUtcNow(), ctx, ct).ConfigureAwait(false);
        else
            await memory
                .MarkStaleAsync([fact.Id], $"{MemoryService.CheckMark}{fact.CheckId}: {outcome.Detail}", ctx, ct)
                .ConfigureAwait(false);
        return outcome;
    }
}

/// <summary>The <c>run-checks</c> job: every live fact with a check not verified recently (<c>{"olderThanMinutes": n}</c> sets how recently).</summary>
public sealed class RunChecksJob(IFactChecks checks) : IJobRunner
{
    public string Kind => "run-checks";

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        // 55, not 60: the hourly job stamps VerifiedAt seconds after it fires, so the fact is due again an hour later
        var minutes = 55;
        if (!string.IsNullOrWhiteSpace(argsJson))
            try
            {
                using var doc = JsonDocument.Parse(argsJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return new JobOutcome(false, "arguments must be a JSON object");
                if (doc.RootElement.TryGetProperty("olderThanMinutes", out var m))
                {
                    if (!m.TryGetInt32(out var n) || n <= 0)
                        return new JobOutcome(false, "olderThanMinutes must be a positive whole number");
                    minutes = n;
                }
            }
            catch (JsonException ex)
            {
                return new JobOutcome(false, $"arguments are not JSON: {ex.Message}");
            }

        var counts = await checks.RunDueAsync(TimeSpan.FromMinutes(minutes), ChangeContext.Hub, ct)
            .ConfigureAwait(false);
        return new JobOutcome(true,
            $"{counts.Ran} checks ran" + (counts.DidNotRun > 0 ? $", {counts.DidNotRun} could not run" : ""));
    }
}
using System.Text;
using AgentsHub.Scheduling;
using AgentsHub.Sessions.HookPerf;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The hook-perf job as the hub's configuration builds it: no project key is assumed.</summary>
public sealed class HookPerfWiringTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookperf-wiring-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Fact]
    public async Task HookPerf_NoProjectInTheConfiguration_OutcomeSaysSo()
    {
        var journal = Path.Combine(_root, "hook-runs.jsonl");
        var now = TimeProvider.System.GetUtcNow();
        await File.WriteAllTextAsync(HookRunJournal.MonthFile(journal, now.UtcDateTime),
            Encoding.UTF8.GetString(HookRunJournal.Line(new HookRun(now.UtcDateTime, "end", 5, 5, 5, 20, "mains", false))),
            TestContext.Current.CancellationToken);
        await using var hub = await TestHub.StartAsync(dataPath: Path.Combine(_root, "hub.db"),
            args: [.. TestHub.AllFeatures, $"--HookPerf:Journal={journal}"]);
        var job = hub.Services.GetServices<IJobRunner>()
            .Single(r => string.Equals(r.Kind, HookPerfJob.JobKind, StringComparison.Ordinal));

        var outcome = await job.RunAsync(null, TestContext.Current.CancellationToken);

        Assert.True(outcome.Ok);
        Assert.Contains("no project is configured (HookPerf:Project)", outcome.Detail, StringComparison.Ordinal);
    }
}

using AgentsHub.Core;
using AgentsHub.Storage;
using Microsoft.Extensions.Logging;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The backup is replaced by a function that writes an empty file named as a verified copy.</summary>
public sealed class BackupServiceTests : IDisposable
{
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
    private readonly ListLogger _log = new();
    private readonly List<DateTimeOffset> _runs = [];
    private readonly CountingClock _time = new(new DateTimeOffset(2026, 10, 6, 1, 0, 0, TimeSpan.Zero));
    private int _failures;

    public BackupServiceTests()
    {
        Directory.CreateDirectory(_dir);
    }

    private DateTimeOffset Start { get; } = new(2026, 10, 6, 1, 0, 0, TimeSpan.Zero);

    private int Runs
    {
        get
        {
            lock (_runs)
            {
                return _runs.Count;
            }
        }
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task NoCopy_RunsAfterTheStartDelay_NotBefore()
    {
        using var service = Service();
        await service.StartedAsync(TestContext.Current.CancellationToken);

        _time.Advance(BackupService.StartDelay - TimeSpan.FromSeconds(1));
        // the start delay, armed by StartedAsync, is the service's only wake-up: it did not fire, so nothing ran
        Assert.Equal(0, _time.Fired);
        Assert.Equal((0, 0), (service.Checks, Runs));

        await AdvanceUntilAsync(service, TimeSpan.FromSeconds(1), () => Runs == 1);
        await service.StoppingAsync(TestContext.Current.CancellationToken);

        Assert.Equal([Start + BackupService.StartDelay], _runs);
        Assert.Single(HubBackup.List(_dir), c => c.Verified);
    }

    [Fact]
    public async Task FreshCopy_NoRunAtStart_ThenOneWhenTheCopyIsAnIntervalOld()
    {
        var copied = Start - TimeSpan.FromHours(20);
        await File.WriteAllBytesAsync(Path.Combine(_dir, HubBackup.FileName(copied)), [],
            TestContext.Current.CancellationToken);
        using var service = Service();
        await service.StartedAsync(TestContext.Current.CancellationToken);

        await AdvanceUntilAsync(service, TimeSpan.FromMinutes(1), () => service.Checks == 1);
        Assert.Equal(0, Runs);

        await AdvanceUntilAsync(service, TimeSpan.FromHours(1), () => Runs == 1);
        await service.StoppingAsync(TestContext.Current.CancellationToken);

        // due at copied + 24 h, seen at the first hourly tick after it
        Assert.InRange(_runs[0], copied + Day, copied + Day + TimeSpan.FromHours(2));
    }

    [Fact]
    public async Task RunsAgainAfterTheInterval_NotEarlier()
    {
        using var service = Service();
        await service.StartedAsync(TestContext.Current.CancellationToken);
        await AdvanceUntilAsync(service, TimeSpan.FromMinutes(1), () => Runs == 1);

        await AdvanceUntilAsync(service, TimeSpan.FromHours(1), () => Runs == 2);
        await AdvanceUntilAsync(service, TimeSpan.FromHours(1), () => Runs == 3);
        await service.StoppingAsync(TestContext.Current.CancellationToken);

        Assert.InRange(_runs[1] - _runs[0], Day, Day + TimeSpan.FromHours(2));
        Assert.InRange(_runs[2] - _runs[1], Day, Day + TimeSpan.FromHours(2));
        Assert.Equal(3, HubBackup.List(_dir).Count);
    }

    [Fact]
    public async Task ThrowingBackup_IsLogged_AndTheNextTickRetries()
    {
        _failures = 2;
        using var service = Service();
        await service.StartedAsync(TestContext.Current.CancellationToken);

        await AdvanceUntilAsync(service, TimeSpan.FromHours(1), () => Runs == 1);
        await service.StoppingAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, _log.Entries.Count(e => e.Level == LogLevel.Error && e.Exception is IOException));
        Assert.All(_log.Entries.Where(e => e.Level == LogLevel.Error), e => Assert.Contains(_dir, e.Message));
        // the first attempt after the start delay, the retries at the hourly ticks
        Assert.InRange(_runs[0] - Start, TimeSpan.FromHours(2), TimeSpan.FromHours(4));
        Assert.Empty(service.Status().Problems);
    }

    [Fact]
    public async Task UnverifiedCopy_IsLogged_Reported_AndRetried()
    {
        var bad = Path.Combine(_dir, HubBackup.FileName(Start + BackupService.StartDelay) + ".bad");
        using var service = new BackupService(new BackupOptions(_dir, Day), _time, _log, async ct =>
        {
            if (!File.Exists(bad))
            {
                await File.WriteAllBytesAsync(bad, [], ct);
                return new BackupResult(bad, 0, TimeSpan.Zero, false, ["integrity: page 3 is never used"]);
            }

            return await CopyAsync(ct);
        });
        await service.StartedAsync(TestContext.Current.CancellationToken);

        await AdvanceUntilAsync(service, TimeSpan.FromMinutes(1), () => service.Checks == 1);
        var status = service.Status();
        Assert.Equal((bad, false, 0), (status.Last?.Path, status.Last?.Verified, status.Copies));
        Assert.Equal(["integrity: page 3 is never used"], status.Problems);
        Assert.Single(_log.Entries,
            e => e.Level == LogLevel.Error && e.Message.Contains(bad) && e.Message.Contains("page 3"));

        await AdvanceUntilAsync(service, TimeSpan.FromHours(1), () => Runs == 1);
        await service.StoppingAsync(TestContext.Current.CancellationToken);
        status = service.Status();
        Assert.Equal((true, 1), (status.Last?.Verified, status.Copies));
        Assert.Empty(status.Problems);
    }

    [Fact]
    public async Task NoBackupDir_WarnsOnce_AndNeverRuns()
    {
        using var service = new BackupService(new BackupOptions(null, Day), _time, _log, CopyAsync);
        await service.StartedAsync(TestContext.Current.CancellationToken);
        _time.Advance(Day + Day);
        // a disabled service arms no timer, so two days on nothing woke
        Assert.Equal(0, _time.Fired);
        await service.StoppingAsync(TestContext.Current.CancellationToken);

        Assert.False(service.Enabled);
        Assert.Equal((0, 0), (service.Checks, Runs));
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("Hub:BackupDir"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RunAsync(TestContext.Current.CancellationToken));
    }

    private BackupService Service()
    {
        return new BackupService(new BackupOptions(_dir, Day), _time, _log, CopyAsync);
    }

    private async Task<BackupResult> CopyAsync(CancellationToken ct)
    {
        if (_failures > 0)
        {
            _failures--;
            throw new IOException("the backup disk is gone");
        }

        var path = Path.Combine(_dir, HubBackup.FileName(_time.GetUtcNow()));
        await File.WriteAllBytesAsync(path, [], ct);
        lock (_runs)
        {
            _runs.Add(_time.GetUtcNow());
        }

        return new BackupResult(path, 0, TimeSpan.Zero, true, []);
    }

    private async Task AdvanceUntilAsync(BackupService service, TimeSpan step, Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++)
        {
            _time.Advance(step);
            // every timer the step fired ends in one check, and after the first check the loop's periodic timer is armed: the
            // service waits on the clock again, so the next step cannot pass a tick unseen
            await Poll.UntilAsync(() => service.Checks == _time.Fired && (service.Checks == 0 || _time.Armed >= 2),
                $"the service back on the clock at {_time.GetUtcNow():u}", TestTimeouts.Hang,
                TestContext.Current.CancellationToken);
        }

        Assert.True(done(), $"not reached: {service.Checks} checks, {Runs} runs, clock {_time.GetUtcNow():u}");
    }

    private sealed class ListLogger : ILogger<BackupService>
    {
        private readonly List<(LogLevel Level, string Message, Exception? Exception)> _entries = [];

        public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }
}

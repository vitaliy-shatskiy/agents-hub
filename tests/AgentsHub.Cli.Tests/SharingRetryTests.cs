using AgentsHub.Install.Upgrade;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class SharingRetryTests
{
    /// <summary>Ticks a retry may take before the drive calls it hung: 5 s are 50 polls, the rest is slack for a lagging continuation.</summary>
    private const int MaxTicks = 2000;

    private const int SharingViolation = unchecked((int)0x80070020);

    private readonly CountingClock _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Run_HeldOpenTwice_WrittenOnTheThirdTry()
    {
        var tries = 0;

        await DriveAsync(() => SharingRetry.RunAsync(() =>
        {
            if (++tries < 3)
                throw new IOException("held open", SharingViolation);
        }, _time, TestContext.Current.CancellationToken));

        Assert.Equal(3, tries);
    }

    [Fact]
    public async Task Run_HeldOpenThroughout_ThrowsAfter5sOfTriesEvery100ms()
    {
        var tries = 0;
        var start = _time.GetUtcNow();

        var failure = await Assert.ThrowsAsync<IOException>(() => DriveAsync(() => SharingRetry.RunAsync(() =>
        {
            tries++;
            throw new IOException("held open", SharingViolation);
        }, _time, TestContext.Current.CancellationToken)));

        Assert.Equal("held open", failure.Message);
        var elapsed = _time.GetUtcNow() - start;
        Assert.True(elapsed >= SharingRetry.Limit, $"gave up after {elapsed}");
        Assert.InRange(tries, 2, (int)(SharingRetry.Limit / SharingRetry.Poll) + 1);
        Assert.Equal((TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)), (SharingRetry.Limit, SharingRetry.Poll));
    }

    [Fact]
    public async Task Run_AnotherError_ThrownAtOnce()
    {
        var tries = 0;

        await Assert.ThrowsAsync<IOException>(() => SharingRetry.RunAsync(() =>
        {
            tries++;
            throw new IOException("disk full", unchecked((int)0x80070070));
        }, _time, TestContext.Current.CancellationToken));

        Assert.Equal(1, tries);
    }

    private Task DriveAsync(Func<Task> start)
    {
        return FakeClockDrive.DriveAsync(start, _time, SharingRetry.Poll, MaxTicks);
    }
}

using System.Reflection;
using AgentsHub.Core;
using AgentsHub.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The warm-up holds the host's starting phase, before the pipe opens; it never fails a start and never holds it past
///     its cap.
/// </summary>
public class WarmupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (HubWarmup Warmup, WarmUpOnlySessions Sessions) Create(TimeSpan cap, TimeProvider? time = null)
    {
        var sessions = DispatchProxy.Create<ISessionService, WarmUpOnlySessions>();
        // a pipe nobody serves: these tests end before the started phase
        var warmup =
            new HubWarmup(sessions, new HubPipe($"agents-hub-test-{Guid.NewGuid():N}"), time ?? TimeProvider.System,
                    NullLogger<HubWarmup>.Instance)
            { StartCap = cap };
        return (warmup, (WarmUpOnlySessions)sessions);
    }

    [Fact]
    public async Task Starting_EndsOnlyWhenTheWarmUpHas()
    {
        var (warmup, sessions) = Create(TimeSpan.FromSeconds(30));
        using var _ = warmup;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sessions.WarmUp = async _ =>
        {
            entered.SetResult();
            // the hold ignores the warm-up's token, as a stuck warm-up does
            await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        };

        var starting = warmup.StartingAsync(Ct);
        // the warm-up is held and the 30 s cap is far off: a start that waits is pending now, one that does not already ended
        await entered.Task.WaitAsync(TestTimeouts.Hang, Ct);
        Assert.False(starting.IsCompleted,
            "the starting phase ended while the warm-up ran: the pipe would open on a cold hub");

        release.SetResult();
        await starting.WaitAsync(TestTimeouts.Hang, Ct);
    }

    [Fact]
    public async Task Starting_AWarmUpThatFails_DoesNotFailTheStart()
    {
        var (warmup, sessions) = Create(TimeSpan.FromSeconds(30));
        using var _ = warmup;
        sessions.WarmUp = _ => throw new InvalidOperationException("no such table");

        var starting = warmup.StartingAsync(Ct);
        await starting.WaitAsync(TestTimeouts.Hang, Ct);
        Assert.True(starting.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Starting_AWarmUpSlowerThanTheCap_IsLeftBehind()
    {
        var clock = new FakeTimeProvider();
        var (warmup, sessions) = Create(TimeSpan.FromSeconds(30), clock);
        using var _ = warmup;
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sessions.WarmUp = async ct =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            finally
            {
                cancelled.SetResult();
            }
        };

        var starting = warmup.StartingAsync(Ct);
        // the cap's timer is armed on the fake clock before the start yields: a tick short of the cap the start still waits
        clock.Advance(TimeSpan.FromSeconds(30) - TimeSpan.FromTicks(1));
        Assert.False(starting.IsCompleted, "the start stopped waiting for the warm-up before its cap");
        clock.Advance(TimeSpan.FromTicks(1));
        await starting.WaitAsync(TestTimeouts.Hang, Ct);
        Assert.False(cancelled.Task.IsCompleted,
            "the warm-up goes on after the cap: only the start stops waiting for it");

        // the stop ends it and waits for it: the stores it reads are disposed afterwards
        await warmup.StoppingAsync(Ct).WaitAsync(TestTimeouts.Hang, Ct);
        Assert.True(cancelled.Task.IsCompleted);
    }

    [Fact]
    public async Task Stopping_AWarmUpThatIgnoresItsToken_EndsAtTheStopDeadline()
    {
        var clock = new FakeTimeProvider();
        var (warmup, sessions) = Create(TimeSpan.FromSeconds(30), clock);
        using var _ = warmup;
        var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // never looks at its token
        sessions.WarmUp = _ => stuck.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        var starting = warmup.StartingAsync(Ct);
        clock.Advance(TimeSpan.FromSeconds(30));
        await starting.WaitAsync(TestTimeouts.Hang, Ct);

        using var deadline = new CancellationTokenSource();
        try
        {
            // nothing is registered on the warm-up's token (the run ignores it), so the stop runs to its wait at once: one that
            // does not wait for the run has returned already
            var stopping = warmup.StoppingAsync(deadline.Token);
            Assert.False(stopping.IsCompleted, "the stop returned while the warm-up ran and before its deadline");
            // the host's stop deadline ends the wait without an exception; the stop of the hub goes on
            await deadline.CancelAsync();
            await stopping.WaitAsync(TestTimeouts.Hang, Ct);
        }
        finally
        {
            stuck.SetResult();
        }
    }
}

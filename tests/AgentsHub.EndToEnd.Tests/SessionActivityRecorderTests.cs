using AgentsHub.Core;
using AgentsHub.Sessions;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Every hook call with a session's envelope is that session's activity, without a write.</summary>
public class SessionActivityRecorderTests
{
    private const string Session = "1a2b3c4d-0b1c-4d2e-8f30-000000000001";

    [Fact]
    public async Task UnaryCall_WithASessionEnvelope_TouchesThatSession_OthersNot()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 21, 20, 0, 0, TimeSpan.Zero));
        var activity = new SessionActivity(time);
        var recorder = new SessionActivityRecorder(activity);
        time.Advance(TimeSpan.FromHours(3));

        var reply = await recorder.UnaryServerHandler(
            new PushRequest { Envelope = new Envelope { Session = Session }, ToolName = "Bash" },
            null!, (_, _) => Task.FromResult(new PushReply()));
        await recorder.UnaryServerHandler(new PushAckRequest { Envelope = new Envelope() }, null!,
            (_, _) => Task.FromResult(new PushAckReply()));

        Assert.NotNull(reply);
        Assert.Equal(time.GetUtcNow(), activity.LastSeen(Session));
        Assert.Null(activity.LastSeen(""));
    }
}

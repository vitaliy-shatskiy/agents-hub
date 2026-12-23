using AgentsHub.Cli.Verbs;
using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

/// <summary>The CLI's call deadline is 5 s unless <c>AGHUB_CALL_DEADLINE_SECONDS</c> names another, as the end-to-end tests do so a busy machine meets the hang guard first.</summary>
public sealed class CallDeadlineTests
{
    private static async Task<(TimeSpan FromStart, TimeSpan FromEnd, string Error)> ListAsync(string? seconds, bool late)
    {
        var hub = new FakeHub();
        hub.Env[Invocation.DeadlineVariable] = seconds;
        if (late)
            hub.Answer("List", _ => throw new RpcException(new Status(StatusCode.DeadlineExceeded, "deadline")));
        var before = DateTime.UtcNow;

        var (_, _, error) = await hub.RunAsync("list");

        var deadline = hub.Deadlines["List"]!.Value;
        return (deadline - before, deadline - DateTime.UtcNow, error);
    }

    [Fact]
    public async Task Call_NoVariable_CarriesTheFiveSecondDeadline()
    {
        var (fromStart, fromEnd, _) = await ListAsync(null, false);

        Assert.True(fromStart >= Invocation.Deadline && fromEnd <= Invocation.Deadline, $"{fromStart} .. {fromEnd}");
    }

    [Fact]
    public async Task Call_VariableSet_CarriesItsDeadline()
    {
        var (fromStart, fromEnd, _) = await ListAsync("60", false);

        Assert.True(fromStart >= TimeSpan.FromSeconds(60) && fromEnd <= TimeSpan.FromSeconds(60), $"{fromStart} .. {fromEnd}");
    }

    [Theory]
    [InlineData("61")]
    [InlineData("2147483647")]
    public async Task Call_VariableOverTheCeiling_CarriesTheCeiling(string seconds)
    {
        var (fromStart, fromEnd, _) = await ListAsync(seconds, false);

        Assert.True(fromStart >= Invocation.DeadlineCeiling && fromEnd <= Invocation.DeadlineCeiling,
            $"{fromStart} .. {fromEnd}");
    }

    [Fact]
    public void DeadlineCeiling_IsTheHangGuard()
    {
        Assert.Equal(TestTimeouts.Hang, Invocation.DeadlineCeiling);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("")]
    [InlineData("99999999999")]
    [InlineData("-3")]
    [InlineData("soon")]
    public async Task Call_VariableNotAPositiveWholeNumber_KeepsTheFiveSecondDeadline(string seconds)
    {
        var (fromStart, fromEnd, _) = await ListAsync(seconds, false);

        Assert.True(fromStart >= Invocation.Deadline && fromEnd <= Invocation.Deadline, $"{fromStart} .. {fromEnd}");
    }

    [Fact]
    public async Task DeadlineExceeded_VariableSet_SaysItsSeconds()
    {
        var (_, _, error) = await ListAsync("60", true);

        Assert.Equal("error: hub did not answer within 60 s\n", error);
    }
}

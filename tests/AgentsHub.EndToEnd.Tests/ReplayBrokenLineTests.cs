using System.Security.Cryptography;
using System.Text;
using AgentsHub.Core.Queue;
using static AgentsHub.EndToEnd.Tests.ReplayKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A queued line no handler can take is rejected and the line behind it applies.</summary>
public sealed class ReplayBrokenLineTests
{
    /// <summary>Lines no handler can take.</summary>
    public static TheoryData<string> BrokenLines =>
    [
        "{\"key\":\"01JTORN\",\"at\":\"2026-",
        "not json at all",
        "{\"key\":7}",
        "[]",
        "{\"key\":\"01JBAD\",\"at\":\"2026-10-06T00:00:00Z\",\"rpc\":\"Add\",\"envelope\":5,\"payload\":{}}",
        "{\"key\":\"01JBAD\",\"at\":\"2026-10-06T00:00:00Z\",\"rpc\":\"Add\",\"envelope\":{\"tokens\":\"many\"},\"payload\":{}}",
        "{\"key\":\"01JBAD\",\"at\":\"2026-10-06T00:00:00Z\",\"rpc\":\"Add\",\"envelope\":{},\"payload\":{\"labels\":\"one\"}}",
        "{\"key\":\"01JBAD\",\"at\":\"2026-10-06T00:00:00Z\",\"rpc\":\"Add\",\"envelope\":{},\"payload\":[]}",
        "{\"key\":\"01JBAD\",\"at\":7,\"rpc\":\"Add\",\"envelope\":{},\"payload\":{}}",
        "{\"key\":\"01JBAD\",\"at\":\"2026-10-06T00:00:00Z\",\"rpc\":\"Ready\",\"envelope\":{},\"payload\":{}}"
    ];

    [Theory]
    [MemberData(nameof(BrokenLines))]
    public async Task BrokenLine_IsRejectedAtOnce_AndTheLineBehindItApplies(string broken)
    {
        await using var env = await CliTestEnv.CreateAsync();
        Assert.Equal(0, (await env.AghubAsync("add --title \"good\"", true)).ExitCode);
        var queued = env.SnapshotQueue().Single();
        env.RestoreQueue(new Dictionary<string, byte[]>
        { [queued.Key] = [.. Encoding.UTF8.GetBytes(broken + "\n"), .. queued.Value] });

        Assert.Equal((1, 0, 1, 1), Counts(await env.ReplayAsync()));

        Assert.Equal(["good"], (await env.ListAsync()).Select(t => t.Title));
        Assert.Single(File.ReadAllLines(Assert.Single(Directory.GetFiles(env.QueueDir))));
    }

    [Theory]
    [InlineData("{\"key\":\"01JTORN\",\"at\":\"2026-")]
    [InlineData("not json at all")]
    [InlineData("{\"key\":7}")]
    [InlineData("[]")]
    public void LineKey_OfALineThatDoesNotDecode_IsItsHash(string line)
    {
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(line))), QueueReplayer.LineKey(line));
    }
}

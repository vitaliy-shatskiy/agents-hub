using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class SiteVerbTests : IDisposable
{
    private readonly string _root = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task SiteEnroll_Plain_TheLinkIsALineOfItsOwn()
    {
        var expires = new DateTimeOffset(new DateTime(2026, 10, 9, 11, 20, 0, DateTimeKind.Local))
            .ToUnixTimeMilliseconds();
        var hub = new FakeHub
        {
            Replies =
            {
                ["SiteEnroll"] = _ => new SiteEnrollReply { Token = "t0k", SitePort = 18960, ExpiresUnixMs = expires }
            }
        };

        var (exit, stdout, stderr) = await hub.RunAsync("site", "enroll");

        Assert.Equal(0, exit);
        // a terminal's click or copy takes the whole line, so the line is the link and nothing else
        Assert.Equal(["http://localhost:18960/enroll#t0k", "Works once, until 09.10.2026 11:20.", ""],
            stdout.Split('\n'), StringComparer.Ordinal);
        Assert.Equal("", stderr);
        Assert.Equal("SiteEnroll", Assert.Single(hub.Calls).Rpc);
    }

    [Fact]
    public async Task SigninLink_Plain_TheLinkIsALineOfItsOwn_AndItsMinutesAreSent()
    {
        var expires = new DateTimeOffset(new DateTime(2026, 10, 9, 13, 20, 0, DateTimeKind.Local))
            .ToUnixTimeMilliseconds();
        var hub = new FakeHub
        {
            Replies =
            {
                ["SiteSigninLink"] = r => new SiteSigninLinkReply
                {
                    Token = "t0k", SitePort = 18960, ExpiresUnixMs = expires,
                    Minutes = ((SiteSigninLinkRequest)r).Minutes
                }
            }
        };

        var (exit, stdout, stderr) = await hub.RunAsync("site", "signin-link", "--minutes", "45");

        Assert.Equal(0, exit);
        Assert.Equal(
        [
            "http://localhost:18960/signin-link?token=t0k",
            "Works once, until 09.10.2026 13:20. The session it opens is read-only and ends at the same time.", ""
        ], stdout.Split('\n'), StringComparer.Ordinal);
        Assert.Equal("", stderr);
        Assert.Equal(45, ((SiteSigninLinkRequest)Assert.Single(hub.Calls).Request).Minutes);
    }

    [Fact]
    public async Task SigninLink_DefaultsTo120Minutes()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["SiteSigninLink"] = r => new SiteSigninLinkReply
                    { Token = "t", SitePort = 1, Minutes = ((SiteSigninLinkRequest)r).Minutes }
            }
        };
        var (exit, _, stderr) = await hub.RunAsync("site", "signin-link");
        Assert.True(exit == 0, stderr);
        Assert.Equal(120, ((SiteSigninLinkRequest)Assert.Single(hub.Calls).Request).Minutes);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("481")]
    [InlineData("-5")]
    public async Task SigninLink_MinutesOutOfRange_NothingSent(string minutes)
    {
        var hub = new FakeHub { Replies = { ["SiteSigninLink"] = _ => new SiteSigninLinkReply() } };
        var (exit, stdout, _) = await hub.RunAsync("site", "signin-link", "--minutes", minutes);
        Assert.NotEqual(0, exit);
        Assert.Equal("", stdout);
        Assert.Empty(hub.Calls);
    }

    // an enrolment link must never wait in the offline queue
    [Fact]
    public async Task SiteVerb_HubDown_ExitsOneNotQueued()
    {
        var queue = Path.Combine(_root, "queue");
        var hub = new FakeHub
        {
            Env = { ["AGHUB_QUEUE_DIR"] = queue, ["LOCALAPPDATA"] = _root },
            Replies = { ["SiteEnroll"] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe")) }
        };

        var (exit, stdout, stderr) = await hub.RunAsync("site", "enroll");

        Assert.Equal(1, exit);
        Assert.Equal("", stdout);
        Assert.StartsWith("error: hub unavailable", stderr, StringComparison.Ordinal);
        Assert.False(Directory.Exists(queue) && Directory.EnumerateFileSystemEntries(queue).Any(), "nothing queued");
    }
}
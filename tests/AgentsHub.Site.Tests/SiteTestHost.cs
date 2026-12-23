using AgentsHub.Site.Persistence;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Site.Tests;

public sealed class SiteTestHost : IAsyncDisposable
{
    public const string Rp = "localhost";

    private SiteTestHost(TempHubDb hub)
    {
        Hub = hub;
        Service = new SiteService(hub.Writer, hub.Reader, hub.Time);
        Store = new SiteUserStore(Service, new FixedChangeContext(Ctx));
    }

    public static ChangeContext Ctx { get; } = new("site:test", null, null, "owner", null);

    public TempHubDb Hub { get; }
    public FakeTimeProvider Time => Hub.Time;
    public SiteService Service { get; }
    public SiteUserStore Store { get; }

    public ValueTask DisposeAsync()
    {
        return Hub.DisposeAsync();
    }

    public static async Task<SiteTestHost> CreateAsync()
    {
        return new SiteTestHost(await TempHubDb.CreateAsync([
            HubContextSpec.For<SiteDbContext>(o => new SiteDbContext(o), true)
        ]));
    }

    public static UserPasskeyInfo Passkey(int n)
    {
        return new UserPasskeyInfo([.. Enumerable.Repeat((byte)n, 16)], [1, 2, 3, 4], DateTimeOffset.UnixEpoch, 0,
            ["internal"], true,
            true, false, [], []);
    }

    private sealed class FixedChangeContext(ChangeContext ctx) : ISiteChangeContext
    {
        public ChangeContext Current => ctx;

        public string RpId => Rp;
    }
}
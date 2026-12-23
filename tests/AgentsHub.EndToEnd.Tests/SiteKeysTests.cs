using AgentsHub.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A redeploy to a new bin folder keeps the signed-in browsers signed in.</summary>
public sealed class SiteKeysTests : IDisposable
{
    private readonly string _tmp = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        Directory.Delete(_tmp, true);
    }

    [Fact]
    public async Task Unprotect_InstallInAnotherBinFolder_ReadsThePreviousInstallsCookie()
    {
        // given: two installs, each in its own bin folder (the content root), over one data folder
        await using var before = Install("bin-1");
        await using var after = Install("bin-2");
        var cookie = Protector(before).Protect("signed in");

        // when: the new install reads the old install's payload
        var read = Protector(after).Unprotect(cookie);

        // then: it unprotects, so the site cookie still signs the user in
        Assert.Equal("signed in", read);
    }

    private static IDataProtector Protector(WebApplication app)
    {
        return app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("site cookie");
    }

    /// <summary>Never started; <paramref name="bin" /> is its content root.</summary>
    private WebApplication Install(string bin)
    {
        var root = Directory.CreateDirectory(Path.Combine(_tmp, bin)).FullName;
        var b = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = root,
            EnvironmentName = "Production"
        });
        b.Configuration["Hub:DataPath"] = Path.Combine(_tmp, "data", "hub.db");
        b.AddSiteHosting(new SiteOptions(SiteOptions.DefaultPort, root));
        return b.Build();
    }
}

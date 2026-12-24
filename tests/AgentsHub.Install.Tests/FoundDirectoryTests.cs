using AgentsHub.Install.Machine;
using W = AgentsHub.Install.Tests.Fakes.FirstInstall.FirstInstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary>
///     A data or outside backup directory that exists before the first install is trusted only when Administrators or
///     SYSTEM own it and it is no link; a refused one stops the install before it is closed.
/// </summary>
public sealed class FoundDirectoryTests
{
    [Theory]
    [InlineData(W.DataDir)]
    [InlineData(W.BackupDir)]
    public async Task FirstInstall_FoundDirectoryAUserOwns_FailsNamingTheOwnerNotClosed(string dir)
    {
        var world = new W();
        var plan = world.Plan();
        world.Fake.Files.AddDirectory(dir);
        world.Fake.AccessControl.Set(dir, W.Inheriting() with { Owner = W.OwnerSid });

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.NotEqual(0, outcome.Exit);
        Assert.Contains(outcome.Lines, l => l.Contains($"{dir} exists and is owned by {W.OwnerSid}, not by Administrators or SYSTEM",
            StringComparison.Ordinal));
        Assert.DoesNotContain(world.Fake.Log.Writes, c => c.StartsWith($"acl protect {dir} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FirstInstall_FoundDataDirectoryALink_FailsNotClosed()
    {
        var world = new W();
        var plan = world.Plan();
        world.Fake.Files.AddReparsePoint(W.DataDir);
        world.Fake.Links.Set(new LinkFacts(W.DataDir, LinkKind.Junction, @"D:\elsewhere"));
        world.Fake.AccessControl.Set(W.DataDir, W.Inheriting());

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.NotEqual(0, outcome.Exit);
        Assert.Contains(outcome.Lines, l => l.Contains($"{W.DataDir} is a link", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Fake.Log.Writes, c => c.StartsWith($"acl protect {W.DataDir} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FirstInstall_FoundDataDirectoryAdministratorsOwn_Trusted()
    {
        var world = new W();
        var plan = world.Plan();
        world.Fake.Files.AddDirectory(W.DataDir);
        world.Fake.AccessControl.Set(W.DataDir, W.Inheriting());

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
    }
}

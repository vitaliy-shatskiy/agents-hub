using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;

namespace AgentsHub.Memory.Tests;

[Trait("Category", "Integration")]
public sealed class BackFlowRootMatchTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static string AliasOfRootParent(BackFlowHost h)
    {
        var alias = Path.Combine(h.Tree, "alias");
        ImportTests.Junction(alias, Path.GetDirectoryName(h.Root)!);
        return Path.Combine(alias, Path.GetFileName(h.Root));
    }

    [Fact]
    public async Task ThroughAJunctionToTheRoot_Accepted_TheEditFlowsBack()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var viaLink = Path.Combine(AliasOfRootParent(h), "kettle.md");
        File.WriteAllText(h.PathOf("kettle.md"),
            BackFlowHost.Kettle.Replace("every month", "every week", StringComparison.Ordinal));

        var result = await h.BackFlow.FileChangedAsync(viaLink, ChangeContext.Hub, None);

        Assert.Equal(1, result.Updated);
        Assert.Equal(RealPaths.Resolve(h.PathOf("kettle.md")), result.Path, OperatingSystem.IsWindows());
    }

    [Fact]
    public async Task ThroughAJunctionToOutsideEveryRoot_Refused()
    {
        await using var h = await BackFlowHost.CreateAsync();
        var outside = Directory.CreateDirectory(Path.Combine(h.Tree, "elsewhere", "memory")).FullName;
        File.WriteAllText(Path.Combine(outside, "kettle.md"), BackFlowHost.Kettle);
        var alias = Path.Combine(h.Tree, "alias");
        ImportTests.Junction(alias, Path.GetDirectoryName(outside)!);

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.BackFlow.FileChangedAsync(Path.Combine(alias, "memory", "kettle.md"), ChangeContext.Hub, None));
        Assert.Contains("under no configured memory root", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThroughADanglingJunctionOutsideEveryRoot_Refused()
    {
        await using var h = await BackFlowHost.CreateAsync();
        var gone = Directory.CreateDirectory(Path.Combine(h.Tree, "gone")).FullName;
        var alias = Path.Combine(h.Tree, "alias");
        ImportTests.Junction(alias, gone);
        Directory.Delete(gone);

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.BackFlow.FileChangedAsync(Path.Combine(alias, "memory", "kettle.md"), ChangeContext.Hub, None));
        Assert.Contains("under no configured memory root", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThroughAJunction_DotDotOutOfTheRoot_Refused()
    {
        // passes without the real-path match too: it pins that GetFullPath folds the .. before either match runs
        await using var h = await BackFlowHost.CreateAsync();
        File.WriteAllText(Path.Combine(h.Tree, "elsewhere.md"), BackFlowHost.Kettle);
        var walk = Path.Combine(AliasOfRootParent(h), "..", "..", "elsewhere.md");

        await Assert.ThrowsAsync<RefusedException>(() => h.BackFlow.FileChangedAsync(walk, ChangeContext.Hub, None));
    }

    private static BackFlowService ThroughLinkedRoot(BackFlowHost h)
    {
        return new BackFlowService(h.Db.Reader, h.Importer, h.Generator,
            [new MemoryRoot(AliasOfRootParent(h), "Personal", null)], TimeProvider.System);
    }

    [Fact]
    public async Task RootConfiguredThroughAJunction_FileByItsRealPath_Accepted()
    {
        await using var h = await BackFlowHost.CreateAsync();
        using var flow = ThroughLinkedRoot(h);

        var result = await flow.FileChangedAsync(h.PathOf("kettle.md"), ChangeContext.Hub, None);

        Assert.Equal(RealPaths.Resolve(h.PathOf("kettle.md")), result.Path, OperatingSystem.IsWindows());
    }

    [Fact(Timeout = 60_000)]
    public async Task JunctionCycle_Unresolvable_Refused()
    {
        await using var h = await BackFlowHost.CreateAsync();
        using var flow = ThroughLinkedRoot(h);
        var a = Path.Combine(h.Root, "loopA");
        var b = Path.Combine(h.Root, "loopB");
        ImportTests.Junction(b, a);
        ImportTests.Junction(a, b);

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            flow.FileChangedAsync(Path.Combine(a, "kettle.md"), ChangeContext.Hub,
                TestContext.Current.CancellationToken));
        Assert.Contains("under no configured memory root", refused.Message, StringComparison.Ordinal);
    }
}
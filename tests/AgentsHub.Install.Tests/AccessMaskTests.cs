using AgentsHub.Install.Grants;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Grants.GrantWorld;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The access masks the grant planner reads entries against, pinned as literals: exactly the mask counts as present,
///     one bit short does not.
/// </summary>
public sealed class AccessMaskTests
{
    private const int HubRead = 0x1 | 0x8 | 0x80 | 0x20000;
    private const int ReadExecute = 0x200A9;
    private const int Modify = 0x301BF;

    public static TheoryData<int, bool> HubReadCases => Cases(HubRead);

    public static TheoryData<int, bool> ReadExecuteCases => Cases(ReadExecute);

    public static TheoryData<int, bool> ModifyCases => Cases(Modify);

    [Theory]
    [MemberData(nameof(HubReadCases))]
    public void Plan_MemoryRootEntryOfHubReadMask_PresentOnlyWhenWhole(int mask, bool whole)
    {
        var w = new GrantWorld();
        w.Dir(Root0, dacl: [Allow(Account, mask), .. Closed()]);

        var plan = GrantPlanner.Plan(Options([new MemoryRoot(0, Root0, "personal", null)]), w.Guard);

        Assert.Equal(whole ? GrantAction.Present : GrantAction.Grant, plan.MemoryRoots[0].Action);
    }

    [Theory]
    [MemberData(nameof(ReadExecuteCases))]
    public void Plan_OwnerBinEntryOfReadExecuteMask_PresentOnlyWhenWhole(int mask, bool whole)
    {
        var w = new GrantWorld();
        w.Dir(DataDir + @"\bin", dacl: [Allow(Owner, mask), .. Closed()]);

        var plan = GrantPlanner.Plan(Options([]), w.Guard);

        Assert.Equal(whole, plan.OwnerBin?.Action == GrantAction.Present);
    }

    [Theory]
    [MemberData(nameof(ModifyCases))]
    public void Plan_EcoFolderOwnerEntryOfModifyMask_PresentOnlyWhenWhole(int mask, bool whole)
    {
        var w = new GrantWorld();
        w.Dir(Path.GetDirectoryName(EcoFlag)!, isProtected: true, // a constant full path: it has a directory
            dacl: [Allow(Owner, mask), Allow(LocalSystem, Full), Allow(Administrators, Full), Allow(Account, GrantSpec.ReadMask)]);

        var plan = GrantPlanner.Plan(Options([], ecoFlag: EcoFlag), w.Guard);

        Assert.Equal(whole ? EcoFolderAction.Present : EcoFolderAction.Close, plan.Eco?.Action);
    }

    /// <summary>The whole mask, then the mask without each one of its bits.</summary>
    private static TheoryData<int, bool> Cases(int mask)
    {
        var cases = new TheoryData<int, bool> { { mask, true } };
        for (var bit = 1; bit != 0; bit <<= 1)
            if ((mask & bit) != 0)
                cases.Add(mask & ~bit, false);
        return cases;
    }
}

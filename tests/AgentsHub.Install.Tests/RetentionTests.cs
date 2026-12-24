using AgentsHub.Install.Machine;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Tests.Fakes;

namespace AgentsHub.Install.Tests;

/// <summary>
///     Bin retention: which version directories stay, what the dry run lists, in-use, links and leftovers, and where a build
///     is published.
/// </summary>
public sealed class RetentionTests
{
    private const string Bin = @"C:\ProgramData\AgentsHub\bin";
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static readonly Dictionary<string, Action> Rows = new(StringComparer.Ordinal)
    {
        ["first install keeps 2 others"] = AfterFirstInstall_FiveOldVersions_KeepsTheTwoNewest,
        ["best effort"] = AfterFirstInstall_ListingFails_OneLineNoThrow,
        ["upgrade keeps current and rollback"] = AfterUpgrade_RetainOne_KeepsCurrentAndRollback,
        ["dry run lists what the run deletes"] = PreviewUpgrade_BeforeTheSwap_ListsWhatTheRunDeletes,
        ["files and other directories stay"] = Prune_FilesAndNonVersionDirectories_Untouched,
        ["links neither followed nor deleted"] = Prune_LinksNamedLikeVersions_NeitherFollowedNorDeleted,
        ["replaced version kept however old"] = Prune_ReplacedVersionInKeep_KeptHoweverOld,
        ["current's target not counted"] = Prune_CurrentPointsElsewhere_NeitherCountedNorDeleted,
        ["newest by creation time"] = Prune_Names_OrderedByCreationNotName,
        ["started from a directory"] = Prune_ProgramRunsFromOldVersion_ThatOneKept,
        ["a program runs through current"] = Prune_ProgramRunsThroughCurrent_NothingRemoved,
        ["rename refused"] = Prune_RenameRefused_SkippedAsInUse,
        ["dry run names in use as kept"] = DryRun_DirectoryInUse_NamedAsSkippedNeverAsRemoved,
        ["stamped siblings count with their version"] = Prune_StampedSiblings_CountWithTheirVersion,
        ["reinstall from a stamped sibling"] = Prune_ReinstalledFromStampedSibling_ReplacedDirectoryGoes,
        ["renamed aside before deletion"] = Prune_RemovedDirectory_RenamedOldBeforeDeleted,
        ["a deletion that fails is left behind"] = Prune_DeleteFails_LeftBehindLine,
        ["a dry run never deletes"] = DryRun_ManySuperseded_WritesNothing,
        ["a new directory"] = For_DirectoryAbsent_IsTheDirectory,
        ["a new stamped sibling"] = For_DirectoryAndSiblingExist_NextNumberedSibling,
    };

    public static TheoryData<string> RowIds => [.. Rows.Keys];

    [Theory]
    [MemberData(nameof(RowIds))]
    public void EveryRetentionCase_Holds(string row)
    {
        Assert.True(Rows.TryGetValue(row, out var check), row);
        check();
    }

    /// <summary>Version directories created a minute apart, current pointing at <paramref name="current" />.</summary>
    private static FakeMachine NewBin(string current, params string[] names)
    {
        var fake = new FakeMachine();
        fake.Files.AddDirectory(Bin);
        foreach (var name in names)
        {
            fake.Files.AddFile($@"{Bin}\{name}\AgentsHub.Core.exe", [1]);
            fake.Time.Advance(TimeSpan.FromMinutes(1));
        }

        fake.Files.AddReparsePoint($@"{Bin}\current");
        fake.Links.Set(new LinkFacts($@"{Bin}\current", LinkKind.Junction, $@"{Bin}\{current}"));
        return fake;
    }

    private static string Names(FakeMachine fake)
    {
        return string.Join(',',
            fake.Machine.Files.List(Bin).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase));
    }

    private static string Dir(string name)
    {
        return $@"{Bin}\{name}";
    }

    private static void AfterFirstInstall_FiveOldVersions_KeepsTheTwoNewest()
    {
        var fake = NewBin("v6", "v1", "v2", "v3", "v4", "v5", "v6");

        var lines = new BinRetention(fake.Machine).AfterFirstInstall(Bin, "v6", Dir("v6"));

        Assert.Equal("current,v4,v5,v6", Names(fake));
        Assert.Empty(lines);
        Assert.Equal(Dir("v6"), fake.Machine.Links.Read($@"{Bin}\current")?.Target);
    }

    private static void AfterFirstInstall_ListingFails_OneLineNoThrow()
    {
        var fake = NewBin("v2", "v1", "v2");
        fake.Log.Fail($"file list {Bin}", c => new IOException(c));

        var lines = new BinRetention(fake.Machine).AfterFirstInstall(Bin, "v2", Dir("v2"));

        Assert.StartsWith("superseded directories of v2 not cleared: ", Assert.Single(lines), StringComparison.Ordinal);
    }

    private static void AfterUpgrade_RetainOne_KeepsCurrentAndRollback()
    {
        var fake = NewBin("v6", "v1", "v2", "v3", "v4", "v5", "v6");

        var lines = new BinRetention(fake.Machine).AfterUpgrade(Bin, "v6", Dir("v6"), Dir("v2"));

        Assert.Equal("current,v2,v6", Names(fake));
        Assert.Empty(lines);
    }

    private static void PreviewUpgrade_BeforeTheSwap_ListsWhatTheRunDeletes()
    {
        var fake = NewBin("v5", "v1", "v2", "v3", "v4", "v5");
        fake.Files.AddDirectory(Dir("notes"));
        var retention = new BinRetention(fake.Machine);

        var lines = retention.PreviewUpgrade(Bin, "v6", Dir("v6"), Dir("v5"));

        Assert.Equal(["v1", "v2", "v3", "v4"], lines.Select(l => l.Replace($"would remove {Bin}\\", "", StringComparison.Ordinal)), StringComparer.Ordinal);
        Assert.Empty(fake.Log.Writes);
        // the run after the swap deletes exactly those
        fake.Files.AddFile($@"{Dir("v6")}\AgentsHub.Core.exe", [1]);
        fake.Links.Set(new LinkFacts($@"{Bin}\current", LinkKind.Junction, Dir("v6")));
        retention.AfterUpgrade(Bin, "v6", Dir("v6"), Dir("v5"));
        Assert.Equal("current,notes,v5,v6", Names(fake));
    }

    private static void Prune_FilesAndNonVersionDirectories_Untouched()
    {
        var fake = NewBin("v6", "v1", "v2", "v3", "v4", "v5", "v6");
        fake.Files.AddFile($@"{Bin}\swap-journal.json", [1]);
        fake.Files.AddDirectory(Dir("notes"));

        new BinRetention(fake.Machine).Prune(Bin, "v6", [Dir("v6")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,notes,swap-journal.json,v4,v5,v6", Names(fake));
    }

    private static void Prune_LinksNamedLikeVersions_NeitherFollowedNorDeleted()
    {
        var fake = NewBin("v5", "v1", "v2", "v3", "v4", "v5");
        fake.Files.AddFile(@"C:\outside\AgentsHub.Core.exe", [1]);
        foreach (var link in new[] { "v0", "v9", "v5.old-" + Id })
        {
            fake.Files.AddReparsePoint(Dir(link));
            fake.Links.Set(new LinkFacts(Dir(link), LinkKind.Junction, @"C:\outside"));
            // the target's AgentsHub.Core.exe as a read through the link sees it
            fake.Files.AddFile($@"{Dir(link)}\AgentsHub.Core.exe", [1]);
        }

        var lines = new BinRetention(fake.Machine).Prune(Bin, "v5", [Dir("v5")], BinRetention.FirstInstallRetain);

        Assert.Equal($"current,v0,v3,v4,v5,v5.old-{Id},v9", Names(fake));
        Assert.NotNull(fake.Machine.Files.Stat(@"C:\outside\AgentsHub.Core.exe"));
        Assert.Contains(lines, l => string.Equals(l, $"skipped {Dir("v5.old-" + Id)}: a link", StringComparison.Ordinal));
    }

    private static void Prune_ReplacedVersionInKeep_KeptHoweverOld()
    {
        var fake = NewBin("v6", "v1", "v2", "v3", "v4", "v5", "v6");

        new BinRetention(fake.Machine).Prune(Bin, "v6", [Dir("v6"), Dir("v2")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v2,v5,v6", Names(fake));
    }

    private static void Prune_CurrentPointsElsewhere_NeitherCountedNorDeleted()
    {
        var fake = NewBin("v3", "v1", "v2", "v3", "v4");

        var lines = new BinRetention(fake.Machine).Prune(Bin, "v4", [Dir("v4")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v1,v2,v3,v4", Names(fake));
        Assert.Empty(lines);
    }

    private static void Prune_Names_OrderedByCreationNotName()
    {
        var fake = NewBin("e", "c", "a", "f", "b", "e");

        new BinRetention(fake.Machine).Prune(Bin, "e", [Dir("e")], BinRetention.FirstInstallRetain);

        Assert.Equal("b,current,e,f", Names(fake));
    }

    private static void Prune_ProgramRunsFromOldVersion_ThatOneKept()
    {
        var fake = NewBin("v5", "v1", "v2", "v3", "v4", "v5");
        fake.Processes.Add(new ProcessFacts(7, FakeMachine.Start, $@"{Dir("v1")}\PING.EXE"));

        var lines = new BinRetention(fake.Machine).Prune(Bin, "v5", [Dir("v5")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v1,v3,v4,v5", Names(fake));
        Assert.Contains(lines, l => l.StartsWith($"skipped {Dir("v1")}: in use", StringComparison.Ordinal));
    }

    private static void Prune_ProgramRunsThroughCurrent_NothingRemoved()
    {
        var fake = NewBin("v5", "v1", "v2", "v3", "v4", "v5");
        fake.Processes.Add(new ProcessFacts(7, FakeMachine.Start, $@"{Bin}\current\cli\aghub.exe"));

        var lines = new BinRetention(fake.Machine).Prune(Bin, "v5", [Dir("v5")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v1,v2,v3,v4,v5", Names(fake));
        Assert.StartsWith("skipped the superseded directories of v5 and older versions: ", Assert.Single(lines),
            StringComparison.Ordinal);
        Assert.Empty(fake.Log.Writes);
    }

    private static void Prune_RenameRefused_SkippedAsInUse()
    {
        var fake = NewBin("v4", "v1", "v2", "v3", "v4");
        fake.Log.Fail($"file move {Dir("v1")} {Dir("v1")}.old-{Id}", _ => new IOException("a file in it is open"));

        var lines = new BinRetention(fake.Machine, () => Id).Prune(Bin, "v4", [Dir("v4")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v1,v2,v3,v4", Names(fake));
        Assert.Equal([$"skipped {Dir("v1")}: in use (a file in it is open); a later install removes it"], lines);
    }

    private static void DryRun_DirectoryInUse_NamedAsSkippedNeverAsRemoved()
    {
        var fake = NewBin("v3", "v1", "v2", "v3");
        fake.Processes.Add(new ProcessFacts(7, FakeMachine.Start, $@"{Dir("v1")}\PING.EXE"));

        var lines = new BinRetention(fake.Machine).DryRun(Bin, "v4", [Dir("v4"), Dir("v3")], BinRetention.UpgradeRetain,
            Dir("v4"));

        Assert.Equal("current,v1,v2,v3", Names(fake));
        Assert.Contains(lines, l => l.StartsWith($"skipped {Dir("v1")}: in use", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => string.Equals(l, $"would remove {Dir("v1")}", StringComparison.Ordinal));
        Assert.Contains(lines, l => string.Equals(l, $"would remove {Dir("v2")}", StringComparison.Ordinal));
    }

    private static void Prune_StampedSiblings_CountWithTheirVersion()
    {
        var fake = NewBin("v4", "v1", "v2", "v3", "v3.20261001000000", "v3.20261002000000-2", "v4");
        fake.Files.AddDirectory(Dir("v1.old-" + Id));

        new BinRetention(fake.Machine).Prune(Bin, "v4", [Dir("v4")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v2,v3,v3.20261001000000,v3.20261002000000-2,v4", Names(fake));
    }

    private static void Prune_ReinstalledFromStampedSibling_ReplacedDirectoryGoes()
    {
        var fake = NewBin("v4.20261001000000", "v1", "v2", "v3", "v4", "v4.20261001000000");

        new BinRetention(fake.Machine).Prune(Bin, "v4", [Dir("v4.20261001000000")], BinRetention.FirstInstallRetain);

        Assert.Equal("current,v2,v3,v4.20261001000000", Names(fake));
    }

    private static void Prune_RemovedDirectory_RenamedOldBeforeDeleted()
    {
        var fake = NewBin("v3", "v1", "v2", "v3");

        new BinRetention(fake.Machine, () => Id).Prune(Bin, "v3", [Dir("v3")], BinRetention.UpgradeRetain);

        Assert.Equal([$"file move {Dir("v1")} {Dir("v1")}.old-{Id}", $"file delete-tree {Dir("v1")}.old-{Id}"],
            fake.Log.Writes);
    }

    private static void Prune_DeleteFails_LeftBehindLine()
    {
        var fake = NewBin("v3", "v1", "v2", "v3");
        fake.Log.Fail($"file delete-tree {Dir("v1")}.old-{Id}", _ => new UnauthorizedAccessException("denied"));

        var lines = new BinRetention(fake.Machine, () => Id).Prune(Bin, "v3", [Dir("v3")], BinRetention.UpgradeRetain);

        Assert.Equal([$"left behind {Dir("v1")}.old-{Id} (denied); a later install removes it"], lines);
    }

    private static void DryRun_ManySuperseded_WritesNothing()
    {
        var fake = NewBin("v6", "v1", "v2", "v3", "v4", "v5", "v6", "v6.20261001000000");

        var lines = new BinRetention(fake.Machine).DryRun(Bin, "v6", [Dir("v6")], BinRetention.UpgradeRetain, Dir("v6"));

        Assert.Equal(5, lines.Count);
        Assert.Empty(fake.Log.Writes);
        Assert.Equal("current,v1,v2,v3,v4,v5,v6,v6.20261001000000", Names(fake));
    }

    private static void For_DirectoryAbsent_IsTheDirectory()
    {
        var fake = NewBin("v1", "v1");

        Assert.Equal(Dir("v2"), PublishStage.For(fake.Machine, Dir("v2")));
    }

    private static void For_DirectoryAndSiblingExist_NextNumberedSibling()
    {
        var fake = NewBin("v1", "v1");
        var stamp = fake.Time.GetUtcNow().ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"{Dir("v1")}.{stamp}", PublishStage.For(fake.Machine, Dir("v1")));
        fake.Files.AddDirectory($"{Dir("v1")}.{stamp}");

        Assert.Equal($"{Dir("v1")}.{stamp}-2", PublishStage.For(fake.Machine, Dir("v1")));
    }
}

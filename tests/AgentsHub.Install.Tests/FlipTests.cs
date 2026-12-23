using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Flip;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Flip.FlipWorld;

namespace AgentsHub.Install.Tests;

/// <summary>
///     flip-grant, flip-revoke, restore-access and flip-accept on the fake machine, and the golden live log's flip
///     records, each revoked clean on its own tree.
/// </summary>
public sealed partial class FlipTests
{
    private const string E1 = Root + @"\e1.md";
    private const string E2 = Root + @"\e2.md";
    private const string Sub = Root + @"\sub";
    private const string E3 = Sub + @"\e3.md";

    private static readonly Dictionary<string, Func<Task>> Rows = new(StringComparer.Ordinal)
    {
        ["a root or a directory inside one: one Modify line on its real path, nothing changed"] = Sync(PlanOnRoot),
        ["refused outside every root, above one, on a drive and a profile"] = Sync(PlanRefusals),
        ["refused on a link and through a link, the reason naming the real path"] = Sync(PlanOnLinks),
        ["present with its own Modify; the links inside are listed"] = Sync(PlanPresentAndLinks),
        ["Modify that no record covers refuses the grant"] = Sync(UncoveredModifyRefused),
        ["an entry the account owns or may write refuses the grant, nothing recorded"] = Sync(ResidueRefusesGrant),
        ["a record a run cut short left without its list after is completed"] = Sync(CutShortCompleted),
        ["logged before applied, the tree recorded, the list after read back"] = Sync(GrantRecorded),
        ["a re-flip records anew: one row, the old record replaced"] = Sync(ReflipReplaces),
        ["an entry that cannot be read refuses the grant, nothing recorded"] = Sync(UnreadableRefusesGrant),
        ["still flipped, the hub unsure or down: refused, nothing changed; no record, nothing asked"] = StillFlippedRefusedAsync,
        ["round trip: every list as before, the record gone; a dry run changes nothing"] = RoundTripAsync,
        ["a card protected while flipped is left and named; the record stays, a second revoke says the same"] = ProtectedCardLeftAsync,
        ["a directory list changed since the grant: nothing restored"] = ChangedDirectoryRefusedAsync,
        ["a revoke cut short after the directory was put back finishes the rest"] = CutShortRevokeFinishesAsync,
        ["owners back: a recorded entry its owner, a card made while flipped the directory's"] = OwnersBackAsync,
        ["an incomplete record and a changed list: run flip-grant again"] = IncompleteRecordRefusedAsync,
        ["a subdirectory made and protected while flipped: it and what is in it are named"] = ProtectedSubdirectoryNamedAsync,
        ["an entry that cannot be read or listed is named, never skipped"] = UnreadableNamedAsync,
        ["restore-access writes exactly the recorded entry; the sibling untouched; then the revoke ends clean"] = RestoreAccessWritesAsync,
        ["restore-access refusals: relative 2, lone surrogate 1, unrecorded 1, gone 1, lock held 2"] = RestoreAccessRefusalsAsync,
        ["restore-access takes the newest grant's record"] = RestoreAccessNewestAsync,
        ["restore-access gives the recorded owner back where the hub account owns the entry"] = RestoreAccessOwnerBackAsync,
        ["flip-revoke with no record: nothing removed, the residue named, exit 1"] = NoRecordResidueAsync,
        ["flip-revoke: relative 2, lock held 2, nothing changed"] = RevokeBlockedAsync,
        ["keep-flip-grants keeps every flip grant and every grant on its directory or above"] = Sync(KeepFilter),
        ["the live log's flip rows parse; each record revokes clean on its own tree; the row without one stays"] = GoldenRecordsAsync,
        ["an empty value exits 2 for every flip verb, nothing read"] = EmptyValuesAsync,
        ["a recorded entry outside its directory or behind a junction is never written"] = RecordContainedAsync,
        ["the flip directory behind a link now: nothing restored"] = DirectoryRedirectedAsync,
        ["restore-access while still flipped, and on the flip directory itself: refused"] = RestoreAccessGuardsAsync,
        ["no flip message carries a command line to paste"] = NoPasteCommandsAsync,
        ["control, format and separator characters in a path are shown escaped"] = Sync(PathShownAsData),
        ["restore-access writes the record read under the lock"] = RecordReadUnderLockAsync,
        ["flip-accept keeps the owner's change: the revoke stops naming it"] = AcceptKeepsChangeAsync,
        ["a card made while flipped with entries of its own is named"] = GroupEntryNamedAsync,
        ["a recorded directory that is gone keeps its record, exit 1"] = MovedDirectoryKeptAsync,
        ["no access list is a write right; a final path on a share refuses the grant"] = Sync(NoAclAndShare),
    };

    public static TheoryData<string> RowNames => new(Rows.Keys);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(RowNames))]
    public async Task EveryFlipCase_Holds(string row)
    {
        Assert.True(Rows.TryGetValue(row, out var check), row);
        await check();
    }

    private static FlipWorld World()
    {
        var w = new FlipWorld();
        w.Make(E1);
        w.Make(E2);
        w.Make(Sub, true);
        w.Make(E3);
        return w;
    }

    private static VerbRun Grant(FlipWorld w, bool apply = true, string directory = Root)
    {
        return FlipGrantRun.Run(w.Setup, Roots, directory, apply);
    }

    /// <summary>The grant made, and the children inheriting it as Windows propagates it.</summary>
    private static FlipWorld Flipped(FlipWorld? world = null)
    {
        var w = world ?? World();
        var run = Grant(w);
        Assert.True(run.Exit == VerbRun.Clean, string.Join('\n', run.Lines));
        w.Propagate(Root);
        return w;
    }

    private static Task<VerbRun> RevokeAsync(FlipWorld w, int answer = 0, bool apply = true, string directory = Root)
    {
        return FlipRevokeRun.RunAsync(w.Setup, w.Ask(answer), directory, apply, Ct);
    }

    private static Task<VerbRun> RestoreAsync(FlipWorld w, string entry, int answer = 0, bool apply = true)
    {
        return RestoreAccessRun.RunAsync(w.Setup, w.Ask(answer), entry, apply, Ct);
    }

    private static List<JsonNode?> FlipRows(FlipWorld w)
    {
        return [.. w.Grants.LogRows().Where(r => GrantWorld.Is(r, "right", "modify"))];
    }

    private static void Has(VerbRun run, string text)
    {
        Assert.True(run.Lines.Any(l => l.Contains(text, StringComparison.Ordinal)), $"no line has '{text}':\n{string.Join('\n', run.Lines)}");
    }

    private static Dictionary<string, string> Lists(FlipWorld w, params string[] paths)
    {
        return paths.ToDictionary(p => p, w.Access, StringComparer.OrdinalIgnoreCase);
    }

    private static void PlanOnRoot()
    {
        var w = World();
        var plan = FlipGrants.Plan(w.Grants.Guard, Root + "\\", Roots, Account, [Account]);
        var inside = FlipGrants.Plan(w.Grants.Guard, Sub, Roots, Account, [Account]);
        var dry = Grant(w, false);

        Assert.Equal(GrantAction.Grant, plan.Grant.Action);
        Assert.Equal($"icacls.exe \"{Root}\" /grant \"*{Account}:(OI)(CI)M\" /Q", plan.Grant.Line);
        Assert.Equal(GrantAction.Grant, inside.Grant.Action);
        Assert.Equal(VerbRun.Clean, dry.Exit);
        Has(dry, $"[flip] grant modify: icacls.exe \"{Root}\"");
        Assert.Equal(VerbRun.DryRunLine, dry.Lines[^1]);
        Assert.Empty(w.Writes);
    }

    private static void PlanRefusals()
    {
        var w = World();
        w.Grants.Dir(@"C:\Data\elsewhere");
        var above = Path.GetDirectoryName(Root)!; // a root has a parent
        string Reason(string dir) => FlipGrants.Plan(w.Grants.Guard, dir, Roots, Account, [Account]).Grant.Reason ?? "";

        Assert.Contains("neither a configured memory root nor inside one", Reason(@"C:\Data\elsewhere"), StringComparison.Ordinal);
        Assert.Contains("neither a configured memory root nor inside one", Reason(above), StringComparison.Ordinal);
        Assert.Contains("a drive", Reason(@"C:\"), StringComparison.Ordinal);
        Assert.Contains("is or contains", Reason(GrantWorld.Profile), StringComparison.Ordinal);
        var run = Grant(w, true, @"C:\Data\elsewhere");
        Assert.Equal(VerbRun.Blocked, run.Exit);
        Assert.Empty(w.Writes);
    }

    private static void PlanOnLinks()
    {
        var w = World();
        var projects = Path.GetDirectoryName(Path.GetDirectoryName(Root))!; // a root lies two levels below projects
        w.Grants.Junction(projects + @"\alias", Path.GetDirectoryName(Root)!);
        w.Grants.Junction(projects + @"\direct", Root);

        var through = FlipGrants.Plan(w.Grants.Guard, projects + @"\alias\memory", Roots, Account, [Account]).Grant;
        var link = FlipGrants.Plan(w.Grants.Guard, projects + @"\direct", Roots, Account, [Account]).Grant;

        Assert.Equal(GrantAction.Skip, through.Action);
        Assert.Contains("lies behind the link", through.Reason, StringComparison.Ordinal);
        Assert.Contains(Root, through.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(GrantAction.Skip, link.Action);
        Assert.Contains("is a link", link.Reason, StringComparison.Ordinal);
        Assert.Contains(Root, link.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(w.Writes);
    }

    private static void PlanPresentAndLinks()
    {
        var w = World();
        w.Put(Root, Owner, RootAccess.Replace(";FR;", ";0x1301bf;", StringComparison.Ordinal), true);
        w.Grants.Junction(Root + @"\lnk", GrantWorld.Root1);

        var plan = FlipGrants.Plan(w.Grants.Guard, Root, Roots, Account, [Account]);

        Assert.Equal(GrantAction.Present, plan.Grant.Action);
        Assert.Equal("the hub account has Modify by its own entry already", plan.Grant.Reason);
        Assert.Equal([$@"{Root}\lnk -> {GrantWorld.Root1}"], plan.Links);
    }

    private static void UncoveredModifyRefused()
    {
        var w = World();
        w.Put(Root, Owner, RootAccess.Replace(";FR;", ";0x1301bf;", StringComparison.Ordinal), true);

        var run = Grant(w);

        Assert.Equal(VerbRun.Blocked, run.Exit);
        Has(run, "by an entry no record in");
        Assert.Empty(w.Writes);
    }

    private static void ResidueRefusesGrant()
    {
        var w = World();
        w.Put(E1, Account, w.Access(E1), false);
        w.Put(E2, Owner, w.Access(E2).Replace("D:AI", "D:AI(A;;0x2;;;" + Account + ")", StringComparison.Ordinal), false);

        var run = Grant(w);

        Assert.Equal(VerbRun.Blocked, run.Exit);
        Has(run, $"{E1}: the hub account owns it");
        Has(run, $"{E2}: an allow entry of the hub account with write rights (0x2, its own)");
        Assert.Empty(w.Writes);
        Assert.Empty(w.Grants.LogRows());
    }

    private static void CutShortCompleted()
    {
        var w = Flipped();
        var log = w.Setup.ReadLog();
        log.Rows[0].Node["after"] = null;
        log.Rows[0].State = GrantRow.Pending;
        log.Save();

        var run = Grant(w);

        Assert.Equal(VerbRun.Clean, run.Exit);
        Has(run, "completes the record of a grant a run cut short");
        Has(run, "completed the record of a grant a run cut short");
        var row = Assert.Single(FlipRows(w));
        Assert.Equal(w.Access(Root), (string?)row!["after"]);
        Assert.Equal(GrantRow.Applied, (string?)row["state"]);
    }

    private static void GrantRecorded()
    {
        var w = World();
        var before = Lists(w, Root, E1, E2, Sub, E3);

        var run = Grant(w);

        Assert.Equal(VerbRun.Clean, run.Exit);
        var logged = w.Writes.ToList().FindIndex(c => c.StartsWith("file write-atomic " + GrantWorld.LogPath, StringComparison.Ordinal));
        var written = w.Writes.ToList().FindIndex(c => c.StartsWith("acl write-propagated " + Root, StringComparison.Ordinal));
        Assert.InRange(logged, 0, written - 1);
        var row = Assert.Single(FlipRows(w));
        var recorded = row!["before"]!.AsArray().Select(e => ((string)e!["path"]!, (string)e["access"]!)).ToList();
        Assert.Equal([Root, E1, E2, Sub, E3], recorded.Select(r => r.Item1), StringComparer.Ordinal);
        Assert.All(recorded, r => Assert.Equal(before[r.Item1], r.Item2));
        Assert.Equal(Owner, (string?)row["before"]![0]!["owner"]);
        Assert.Equal("D:AI(A;OICI;0x1301bf;;;" + Account + ")(A;OICIID;FA;;;SY)(A;OICIID;FA;;;BA)(A;OICIID;FA;;;" + Owner + ")", (string?)row["after"]);
        Assert.Equal(w.Access(Root), (string?)row["after"]);
        Assert.Equal(GrantRow.Applied, (string?)row["state"]);
        Assert.Equal($"icacls.exe \"{Root}\" /grant \"*{Account}:(OI)(CI)M\" /Q", (string?)row["line"]);
        Assert.Null(w.Fake.Files.Stat(InstallLock.PathIn(GrantWorld.DataDir)));
    }

    private static void ReflipReplaces()
    {
        var w = Flipped();
        var first = (string?)FlipRows(w)[0]!["utc"];
        // the revoke made by hand: the directory and its children as before, the record left
        w.Put(Root, Owner, RootAccess, true);
        w.Propagate(Root);
        w.Fake.Time.Advance(TimeSpan.FromMinutes(5));

        var run = Grant(w);

        Assert.Equal(VerbRun.Clean, run.Exit);
        var row = Assert.Single(FlipRows(w));
        Assert.False(string.Equals(first, (string?)row!["utc"], StringComparison.Ordinal));
        Assert.Equal(RootAccess, (string?)row["before"]![0]!["access"]);
    }

    private static void UnreadableRefusesGrant()
    {
        var w = World();
        w.Fake.Log.Fail("acl read " + E2, c => new UnauthorizedAccessException(c));

        var run = Grant(w);

        Assert.Equal(VerbRun.Blocked, run.Exit);
        Has(run, $"{E2}: its access list cannot be read");
        Assert.Empty(w.Writes);
    }

    /// <summary>Another live run holds the install lock.</summary>
    private static void HeldLock(FlipWorld w)
    {
        w.Fake.Processes.Add(new ProcessFacts(200, FakeMachine.Start, null));
        w.Fake.Files.AddFile(InstallLock.PathIn(GrantWorld.DataDir),
            Encoding.UTF8.GetBytes($"{{\"pid\":200,\"started\":\"{FakeMachine.Start.UtcDateTime.ToString("o", CultureInfo.InvariantCulture)}\"}}"));
    }

    private static string Json(string text)
    {
        return JsonValue.Create(text).ToJsonString();
    }

    /// <summary>The golden log's redaction placeholders back as this fake machine's paths and SIDs.</summary>
    private static string Placeholders(string json)
    {
        var text = json.Replace("<profile>", GrantWorld.Profile.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("<account-sid>", Account, StringComparison.Ordinal)
            .Replace("<owner-sid>", Owner, StringComparison.Ordinal)
            .Replace("<work-org>", "work-org", StringComparison.Ordinal);
        text = Regex.Replace(text, "<project-(?<n>[0-9]+)>", "p${n}", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(5));
        return Regex.Replace(text, "<local-sid-(?<n>[0-9]+)>", FakeAccounts.MachineDomain + "-${n}", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(5));
    }

    private static Func<Task> Sync(Action check)
    {
        return () =>
        {
            check();
            return Task.CompletedTask;
        };
    }
}

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests.Fakes.Grants;

/// <summary>A fake machine for the grant tests, with helpers that arrange directories, junctions and reparse points.</summary>
internal sealed class GrantWorld
{
    public const string Account = FakeAccounts.MachineDomain + "-1100";
    public const string Owner = FakeAccounts.MachineDomain + "-1001";
    public const string Container = "S-1-15-2-1-2-3-4-5-6-7";
    public const string LocalSystem = "S-1-5-18";
    public const string Administrators = "S-1-5-32-544";
    public const string Users = "S-1-5-32-545";
    public const string DataDir = @"C:\ProgramData\AgentsHub";
    public const string Profile = @"C:\Users\owner";
    public const string Root0 = Profile + @"\.claude\projects\p0\memory";
    public const string Root1 = Profile + @"\.claude\projects\p1\memory";
    public const string Repo = Profile + @"\Desktop\Projects\repo";
    public const string Snapshot = Profile + @"\.claude\agent-usage\agent-usage.json";
    public const string EcoFlag = @"C:\ProgramData\PowerMode\power-mode.json";
    public const string Git = @"C:\Program Files\Git\cmd\git.exe";
    public const int Full = 0x1F01FF;
    public const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    public GrantWorld()
    {
        Dir(DataDir);
        Dir(DataDir + @"\bin");
        Dir(Root0);
        Dir(Root1);
    }

    public FakeMachine Fake { get; } = new();

    public GrantPlaces Places { get; } = new(
        [Profile, @"C:\Users\Public", @"C:\Windows", @"C:\ProgramData", @"C:\Program Files", @"C:\Program Files (x86)"],
        [@"C:\Users", Profile]);

    public GrantGuard Guard => new(Fake.Machine, Places);

    public static string LogPath => Path.Combine(DataDir, InstallLog.FileName);

    public static AccessEntry Allow(string sid, int mask, AceInheritance inheritance = Both)
    {
        return new AccessEntry(sid, AceKind.Allow, mask, inheritance);
    }

    /// <summary>The default list: SYSTEM and Administrators Full, inherited.</summary>
    public static AccessEntry[] Closed()
    {
        return [Allow(LocalSystem, Full, Both | AceInheritance.Inherited), Allow(Administrators, Full, Both | AceInheritance.Inherited)];
    }

    public void Dir(string path, string owner = Administrators, AccessEntry[]? dacl = null, bool isProtected = false)
    {
        Fake.Files.AddDirectory(path);
        Fake.AccessControl.Set(path, new SecurityFacts(owner, isProtected, dacl ?? Closed(), "O:BA"));
    }

    /// <summary>The list a directory the run creates will have, arranged ahead; the directory stays missing.</summary>
    public void Inherits(string path)
    {
        Fake.AccessControl.Set(path, new SecurityFacts(Administrators, false, Closed(), "O:BA"));
    }

    public void File(string path, string owner = Administrators, AccessEntry[]? dacl = null)
    {
        Fake.Files.AddFile(path, [1]);
        Fake.AccessControl.Set(path, new SecurityFacts(owner, false, dacl ?? Closed(), "O:BA"));
    }

    /// <summary>Its directory entry, link facts and the final path Windows reports.</summary>
    public void Junction(string path, string target)
    {
        Fake.Files.AddReparsePoint(path);
        Fake.Links.Set(new LinkFacts(path, LinkKind.Junction, target));
        Fake.Links.SetFinalPath(path, target);
    }

    /// <summary>A final path equal to the path itself is a cloud-files placeholder.</summary>
    public void ReparsePoint(string path, LinkKind kind, string? final)
    {
        Fake.Files.AddReparsePoint(path);
        Fake.Links.Set(new LinkFacts(path, kind, null));
        Fake.Links.SetFinalPath(path, final);
    }

    public static GrantOptions Options(IReadOnlyList<MemoryRoot>? roots = null, string? gitPath = null, string? snapshot = null,
        string? ecoFlag = null, string? hookJournal = null)
    {
        return new GrantOptions(DataDir, @"D:\AgentsHubBackup", Profile + @"\AppData\Local\AgentsHub\queue", hookJournal,
            roots ?? [new MemoryRoot(0, Root0, "personal", null), new MemoryRoot(1, Root1, "work-org", null)], Account, [], Owner,
            gitPath, Container, GoldenMachine.PowerShellCommands, snapshot, snapshot is null ? null : "AgentsHubUsageExport", ecoFlag);
    }

    public IReadOnlyList<AccessEntry> Dacl(string path)
    {
        return Fake.AccessControl.Read(path)?.Dacl ?? [];
    }

    public JsonArray LogRows()
    {
        return Fake.Files.Stat(LogPath) is null
            ? []
            : JsonNode.Parse(Fake.Files.Read(LogPath))!["grants"]!.AsArray(); // a written log always has grants
    }

    public void WriteLog(string json)
    {
        Fake.Files.AddFile(LogPath, Encoding.UTF8.GetBytes(json));
    }

    public static GrantWorld GoldenLogMachine(out IReadOnlyList<JsonNode?> rows)
    {
        var w = new GrantWorld();
        var json = System.IO.File.ReadAllText(Golden("live", "install-log.json"));
        rows = [.. JsonNode.Parse(json)!["grants"]!.AsArray().Select(r => r?.DeepClone())];
        // one list per path: a flipped root holds its read row's entry and its Modify row's
        foreach (var path in rows.GroupBy(r => (string)r!["path"]!, StringComparer.OrdinalIgnoreCase))
            w.Dir(path.Key, dacl: [.. path.Select(r => GrantSpec.Find((string)r!["spec"]!)!.EntryFor((string)r["sid"]!))]); // every golden spec is in the table

        w.WriteLog(json);
        return w;
    }

    public static string Revoke(JsonNode? row)
    {
        var spec = GrantSpec.Find((string)row!["spec"]!)!; // the read rows' specs are in the table
        return $"acl revoke {(string)row["path"]!} {FakeAccessControl.Describe(spec.EntryFor((string)row["sid"]!))}";
    }

    public static GrantWorld TrustedGit()
    {
        var w = new GrantWorld();
        AccessEntry[] trusted = [Allow(Administrators, Full), Allow(LocalSystem, Full)];
        w.Dir(@"C:\", dacl: [Allow(Users, 0x6, AceInheritance.ContainerInherit), .. trusted]);
        w.Dir(@"C:\Program Files", dacl: trusted);
        w.Dir(@"C:\Program Files\Git", dacl: trusted);
        w.Dir(@"C:\Program Files\Git\cmd", dacl: trusted);
        w.File(Git, dacl: trusted);
        return w;
    }


    public static string Row(string path, string sid, string kind, string right, string spec, string extra = "")
    {
        return new JsonObject { ["path"] = path, ["sid"] = sid, ["kind"] = kind, ["right"] = right, ["spec"] = spec, ["state"] = "applied" }
            .ToJsonString().TrimEnd('}') + extra + "}";
    }

    public static string LogJson(params string[] rows)
    {
        return new StringBuilder("{\"version\":1,\"grants\":[").AppendJoin(',', rows).Append("]}").ToString();
    }

    /// <summary>A file of the Golden folder, found from this source file.</summary>
    public static string Golden(string folder, string file)
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "Golden", folder, file)); // a source file always has a directory
    }

    private static string ThisFile([CallerFilePath] string here = "")
    {
        return here;
    }

    public static bool Is(JsonNode? row, string field, string value)
    {
        return Same((string?)row?[field], value);
    }

    public static bool Same(string? a, string b)
    {
        return string.Equals(a, b, StringComparison.Ordinal);
    }

    public static GrantRun Applied(GrantWorld w, GrantOptions options)
    {
        var plan = GrantPlanner.Plan(options, w.Guard);
        Assert.Empty(plan.Blocked);
        return GrantPlanner.Apply(plan, options, w.Guard);
    }
}

using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes;

namespace AgentsHub.Cli.Tests;

/// <summary>Whether <c>bin\current\cli</c> may go on PATH: every directory and entry on it changeable by SYSTEM and Administrators only, a link listed but never entered.</summary>
public sealed class CliPathCheckTests
{
    private const string Bin = @"C:\ProgramData\AgentsHub\bin";
    private const string Version = Bin + @"\v2";
    private const string Current = Bin + @"\current";
    private const string Users = "S-1-5-32-545";

    private readonly FakeMachine _fake = new();

    public CliPathCheckTests()
    {
        _fake.Files.AddFile(Version + @"\cli\aghub.exe", [1]);
        _fake.Files.AddFile(Version + @"\cli\runtimes\win-x64\native\e_sqlite3.dll", [1]);
        _fake.Files.AddReparsePoint(Current);
        _fake.Links.Set(new LinkFacts(Current, LinkKind.Junction, Version));
        foreach (var path in new[] { Bin, Current, Version, Version + @"\cli", Version + @"\cli\aghub.exe", Version + @"\cli\runtimes",
                     Version + @"\cli\runtimes\win-x64", Version + @"\cli\runtimes\win-x64\native", Version + @"\cli\runtimes\win-x64\native\e_sqlite3.dll" })
            _fake.AccessControl.Set(path, Closed());
    }

    private string? Problem => new CliPathCheck(_fake.Machine).Problem(Bin, Version);

    [Fact]
    public void Problem_TreeClosedToSystemAndAdministrators_None()
    {
        Assert.Null(Problem);
    }

    [Fact]
    public void Problem_AFileDeepBelowCliUsersMayWrite_NamedAndPathRefused()
    {
        var dll = Version + @"\cli\runtimes\win-x64\native\e_sqlite3.dll";
        _fake.AccessControl.Set(dll, Closed(new AccessEntry(Users, AceKind.Allow, GrantSpec.ModifyMask, AceInheritance.None)));

        Assert.Equal($"{dll} can be changed by {Users} (access 0x1301BF); do not put {Current}\\cli on PATH", Problem);
    }

    [Fact]
    public void Problem_BinOwnedByAUser_Refused()
    {
        _fake.AccessControl.Set(Bin, Closed() with { Owner = "S-1-5-21-1-2-3-1001" });

        Assert.Equal($@"{Bin} is owned by S-1-5-21-1-2-3-1001; do not put {Current}\cli on PATH", Problem);
    }

    [Fact]
    public void Problem_NoCliDirectory_Refused()
    {
        _fake.Files.DeleteTree(Version + @"\cli");

        Assert.Equal($@"{Version}\cli is not there; do not put {Current}\cli on PATH", Problem);
    }

    [Fact]
    public void Problem_ALinkBelowCli_CheckedItselfNeverEntered()
    {
        var link = Version + @"\cli\linked";
        _fake.Files.AddReparsePoint(link);
        _fake.AccessControl.Set(link, Closed());
        _fake.Files.AddFile(link + @"\below.dll", [1]);
        _fake.AccessControl.Set(link + @"\below.dll", Closed(new AccessEntry(Users, AceKind.Allow, GrantSpec.ModifyMask, AceInheritance.None)));

        Assert.Null(Problem);
        Assert.DoesNotContain(_fake.Log.Calls, c => c.Contains(@"linked\below.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Problem_CurrentPointsOutsideBin_TheCliIsNotTrusted()
    {
        _fake.Links.Set(new LinkFacts(Current, LinkKind.Junction, @"D:\elsewhere\v2"));

        Assert.Equal($@"{Current} is a link to D:\elsewhere\v2, outside the service's binaries {Bin}", Problem);
    }

    private static SecurityFacts Closed(params AccessEntry[] more)
    {
        return new SecurityFacts(WellKnownSids.Administrators, true,
        [
            new AccessEntry(WellKnownSids.LocalSystem, AceKind.Allow, 0x1F01FF, AceInheritance.ObjectInherit | AceInheritance.ContainerInherit),
            new AccessEntry(WellKnownSids.Administrators, AceKind.Allow, 0x1F01FF, AceInheritance.ObjectInherit | AceInheritance.ContainerInherit),
            new AccessEntry(Users, AceKind.Allow, GrantSpec.ReadExecuteMask, AceInheritance.ObjectInherit | AceInheritance.ContainerInherit),
            .. more,
        ], "");
    }
}

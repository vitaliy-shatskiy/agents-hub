using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;

namespace AgentsHub.Cli.Tests;

/// <summary>Which aghub an elevated run may start: the CLI beside the service, never one found on PATH, only under <c>bin</c> with no link on the way but <c>bin\current</c> as a junction into <c>bin</c>.</summary>
public sealed class CliTrustTests
{
    private const string Bin = @"C:\ProgramData\AgentsHub\bin";
    private const string Version = Bin + @"\v2";
    private const string Current = Bin + @"\current";

    private readonly FakeMachine _fake = new();

    [Fact]
    public void Beside_CliDirectoryFirst_ThenTheVersionDirectory_ElseNone()
    {
        Assert.Null(CliTrust.Beside(_fake.Files, Version));

        _fake.Files.AddFile(Version + @"\aghub.exe", [1]);
        Assert.Equal(Version + @"\aghub.exe", CliTrust.Beside(_fake.Files, Version));

        _fake.Files.AddFile(Version + @"\cli\aghub.exe", [1]);
        Assert.Equal(Version + @"\cli\aghub.exe", CliTrust.Beside(_fake.Files, Version));
    }

    [Fact]
    public void Beside_ADirectoryNamedAghubExe_NotTaken()
    {
        _fake.Files.AddDirectory(Version + @"\cli\aghub.exe");

        Assert.Null(CliTrust.Beside(_fake.Files, Version));
    }

    [Fact]
    public void Refusal_TheCliUnderBin_Trusted()
    {
        _fake.Files.AddFile(Version + @"\cli\aghub.exe", [1]);

        Assert.Null(CliTrust.Refusal(_fake.Machine, Version + @"\cli\aghub.exe", Bin));
    }

    [Theory]
    [InlineData(@"C:\Users\owner\.dotnet\tools\aghub.exe")]
    [InlineData(@"C:\ProgramData\AgentsHub\binary\aghub.exe")]
    public void Refusal_ACliOutsideBin_Refused(string cli)
    {
        Assert.Equal($"{cli} is not under the service's binaries {Bin}, the only place whose files administrators alone can replace",
            CliTrust.Refusal(_fake.Machine, cli, Bin));
    }

    [Fact]
    public void Refusal_ALinkOnTheWayDown_Refused()
    {
        _fake.Files.AddReparsePoint(Version + @"\cli");

        Assert.Equal($@"{Version}\cli is a link", CliTrust.Refusal(_fake.Machine, Version + @"\cli\aghub.exe", Bin));
    }

    [Fact]
    public void Refusal_CurrentAJunctionIntoBin_ItsTargetCheckedTheSameWay()
    {
        _fake.Files.AddReparsePoint(Current);
        _fake.Links.Set(new LinkFacts(Current, LinkKind.Junction, Version));
        Assert.Null(CliTrust.Refusal(_fake.Machine, Current + @"\cli\aghub.exe", Bin));

        _fake.Files.AddReparsePoint(Version + @"\cli");
        Assert.Equal($@"{Version}\cli is a link", CliTrust.Refusal(_fake.Machine, Current + @"\cli\aghub.exe", Bin));
    }

    [Fact]
    public void Refusal_CurrentAJunctionOutOfBin_Refused()
    {
        _fake.Files.AddReparsePoint(Current);
        _fake.Links.Set(new LinkFacts(Current, LinkKind.Junction, @"D:\v2"));

        Assert.Equal($@"{Current} is a link to D:\v2, outside the service's binaries {Bin}",
            CliTrust.Refusal(_fake.Machine, Current + @"\cli\aghub.exe", Bin));
    }
}

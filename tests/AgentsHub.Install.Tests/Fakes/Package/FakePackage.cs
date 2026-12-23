using System.Globalization;
using System.Text;
using AgentsHub.Install.Package;
using AgentsHub.Install.Publish;

namespace AgentsHub.Install.Tests.Fakes.Package;

/// <summary>An extracted package on a <see cref="FakeMachine" />, its manifest made by the production code.</summary>
internal static class FakePackage
{
    public const string Root = @"C:\dl\agents-hub-1.4.0-win-x64";
    public const string Version = "1.4.0";
    public const string Commit = "c0ffee00c0ffee00c0ffee00c0ffee00c0ffee00";
    public const string Dotnet = @"C:\Program Files\dotnet";
    public const string ServiceController = @"runtimes\win\lib\net11.0\System.ServiceProcess.ServiceController.dll";

    /// <summary>The runtime the package's programs name, not the one that runs the tests.</summary>
    private const int Major = 11;

    /// <summary>Its <c>cli\aghub.exe</c>.</summary>
    public static string Extract(FakeMachine fake, string root = Root, string version = Version)
    {
        foreach (var file in (string[])
                 [
                     .. StageChecks.Required, .. StageChecks.Worker, "AgentsHub.Core.dll", @"cli\aghub.dll", ServiceController, "LICENSE",
                 ])
            fake.Files.AddFile(Path.Combine(root, file), Encoding.UTF8.GetBytes(file));
        RuntimeConfig(fake, root);
        foreach (var program in (string[])["AgentsHub.Core.dll", "AgentsHub.Worker.Indexer.dll", @"cli\aghub.dll", @"cli\aghub-hook.exe"])
            fake.Files.SetProductVersion(Path.Combine(root, program), $"{version}+c0ffee");
        fake.Files.AddFile(Path.Combine(root, PackageManifest.FileName), PackageManifest.Of(fake.Files, root, version, Commit).ToBytes());
        return Path.Combine(root, "cli", "aghub.exe");
    }

    public static void RuntimeConfig(FakeMachine fake, string root)
    {
        fake.Files.AddFile(Path.Combine(root, "AgentsHub.Core.runtimeconfig.json"), Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $$"""{ "runtimeOptions": { "frameworks": [ { "name": "Microsoft.NETCore.App", "version": "{{Major}}.0.0" }, { "name": "Microsoft.AspNetCore.App", "version": "{{Major}}.0.0" } ] } }""")));
    }

    /// <summary>The package as an install reads it at its start.</summary>
    public static PackageSource Read(FakeMachine fake, string root = Root)
    {
        var read = PackageReader.Read(fake.Files, root);
        return read.Package ?? throw new InvalidOperationException(read.Problem);
    }

    /// <summary>The two shared frameworks in one .NET directory.</summary>
    public static void AddRuntimes(FakeMachine fake, string dotnet = Dotnet, string version = "11.0.1")
    {
        foreach (var name in (string[])["Microsoft.NETCore.App", "Microsoft.AspNetCore.App"])
            fake.Files.AddDirectory(Path.Combine(dotnet, "shared", name, version));
    }
}

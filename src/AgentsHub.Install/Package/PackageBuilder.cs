using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Publish;

namespace AgentsHub.Install.Package;

/// <summary>
///     Makes a package: the stage an install publishes, without the pdbs, with the licences and the manifest, as one zip and
///     its sha256 file. The stage lies beside the zip and is always removed.
/// </summary>
public sealed class PackageBuilder(InstallMachine machine)
{
    private static readonly string[] Programs =
        ["AgentsHub.Core.dll", "AgentsHub.Worker.Indexer.dll", @"cli\aghub.dll", @"cli\aghub-hook.exe"];

    private readonly IFiles _files = machine.Files;

    /// <summary>Exit 2 before anything is written: a version or an output that cannot be used; 1: a step failed, no zip.</summary>
    public async Task<VerbRun> RunAsync(PackRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!PackageVersion.IsValid(request.Version))
            return VerbRun.Block(VerbRun.Blocked, $"version '{request.Version}' is not {PackageVersion.Form}");
        var stage = Path.Join(request.Out, $"agents-hub-{request.Version}-win-x64");
        var zip = stage + ".zip";
        var sum = zip + ".sha256";
        if (new[] { stage, zip, sum }.FirstOrDefault(p => _files.Stat(p) is not null) is { } taken)
            return VerbRun.Block(VerbRun.Blocked, $"{taken} exists: delete it, or name another directory");
        var published = await new HubPublisher(machine).PublishAsync(
            new PublishRequest(request.Repo, stage, request.Tools, request.VsInstallerDir, request.SearchPath, Version: request.Version), ct).ConfigureAwait(false);
        if (published is PublishRefused refused)
            return Failed("publish", refused.Reason);
        try
        {
            DropPdbs(stage);
            Licences(request.Repo, stage);
            // again: the package must hold what the hub needs
            if ((StageChecks.Problem(_files, stage) ?? StageChecks.NoServiceController(_files, stage) ?? OtherVersion(stage, request.Version)) is { } problem)
                return Failed("checks", problem);
            var manifest = PackageManifest.Of(_files, stage, request.Version, request.Commit);
            _files.WriteAtomic(Path.Join(stage, PackageManifest.FileName), manifest.ToBytes());
            var content = Zip(stage);
            _files.WriteAtomic(zip, content);
            _files.WriteAtomic(sum, Encoding.UTF8.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(content))}  {Path.GetFileName(zip)}\n"));
            return new VerbRun(VerbRun.Clean,
            [
                string.Create(CultureInfo.InvariantCulture, $"package {request.Version} of {request.Commit}: {manifest.Files.Count} files, {content.Length:N0} bytes"),
                $"written: {zip}",
                $"written: {sum}",
            ]);
        }
        finally
        {
            _files.DeleteTree(stage);
        }
    }

    private static VerbRun Failed(string step, string why)
    {
        return new VerbRun(VerbRun.Remains, [$"FAILED step '{step}': {why}"]);
    }

    private void DropPdbs(string stage)
    {
        foreach (var pdb in FileTree.Files(_files, stage).Where(f => f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)))
            _files.Delete(pdb);
    }

    private void Licences(string repo, string stage)
    {
        foreach (var file in (string[])["LICENSE", "NOTICE"])
            _files.Copy(Path.Join(repo, file), Path.Join(stage, file));
        FileTree.Copy(_files, Path.Join(repo, "licenses"), Path.Join(stage, "licenses"));
    }

    /// <summary>A build stamp is the version, or the version with <c>+&lt;commit&gt;</c>.</summary>
    private string? OtherVersion(string stage, string version)
    {
        return Programs.Select(p => (Program: p, Says: _files.ProductVersion(Path.Join(stage, p))))
            .Where(p => !string.Equals(p.Says?.Split('+')[0], version, StringComparison.Ordinal))
            .Select(p => $"{p.Program} reports version '{p.Says}', not {version}")
            .FirstOrDefault();
    }

    private byte[] Zip(string stage)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            foreach (var file in FileTree.Files(_files, stage).Order(StringComparer.OrdinalIgnoreCase))
            {
                var entry = zip.CreateEntry(Path.GetRelativePath(stage, file).Replace('\\', '/'), CompressionLevel.SmallestSize);
                entry.LastWriteTime = machine.Time.GetUtcNow();
                using var to = entry.Open();
                to.Write(_files.Read(file));
            }
        }

        return buffer.ToArray();
    }
}

using System.Text.Json;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Package;

/// <summary>Finds the package around a running aghub and checks it whole. The hashes find a damaged package, not a forged one.</summary>
public static class PackageReader
{
    /// <summary>
    ///     The root when <paramref name="image" /> is <c>&lt;root&gt;\cli\aghub.exe</c> with a manifest in the root; else null. A
    ///     damaged manifest still makes it a package, so a run never falls back to a checkout beside it.
    /// </summary>
    public static string? RootOf(IFiles files, string image)
    {
        ArgumentNullException.ThrowIfNull(files);
        var cli = Path.GetDirectoryName(image);
        return string.Equals(Path.GetFileName(image), "aghub.exe", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Path.GetFileName(cli), "cli", StringComparison.OrdinalIgnoreCase) &&
               Path.GetDirectoryName(cli) is { } root && files.Stat(Path.Join(root, PackageManifest.FileName)) is not null
            ? root
            : null;
    }

    /// <summary>The problem names the first file that does not hold: the manifest, or one it names.</summary>
    public static PackageRead Read(IFiles files, string root)
    {
        ArgumentNullException.ThrowIfNull(files);
        var path = Path.Join(root, PackageManifest.FileName);
        byte[] bytes;
        PackageManifest? manifest;
        try
        {
            bytes = files.Read(path);
            manifest = JsonSerializer.Deserialize(bytes, PackageJson.Default.PackageManifest);
        }
        catch (Exception e) when (e is JsonException || PortFailure.Is(e))
        {
            return new PackageRead(null, $"{path} cannot be read ({e.GetBaseException().Message.Trim()})");
        }

        if (manifest is null)
            return new PackageRead(null, $"{path} cannot be read (it holds no object)");
        if (manifest.Problem() is { } problem)
            return new PackageRead(null, $"{path} {problem}");
        return manifest.FirstDamaged(files, root) is { } damaged
            ? new PackageRead(null, damaged)
            : new PackageRead(new PackageSource(root, manifest, bytes), null);
    }
}

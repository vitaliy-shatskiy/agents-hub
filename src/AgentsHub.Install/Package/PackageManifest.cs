using System.Globalization;
using System.Text.Json;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Publish;

namespace AgentsHub.Install.Package;

/// <summary><c>package.json</c> at the root of a package: every other file with its size and hash.</summary>
/// <param name="Commit">The full id of the commit the package was built from.</param>
public sealed record PackageManifest(int Format, string Version, string Commit, IReadOnlyList<PackagedFile> Files)
{
    public const string FileName = "package.json";
    public const int KnownFormat = 1;

    /// <summary>Names every file below <paramref name="root" /> but the manifest itself.</summary>
    public static PackageManifest Of(IFiles files, string root, string version, string commit)
    {
        return new PackageManifest(KnownFormat, version, commit,
        [
            .. FileTree.Files(files, root).Select(f => Path.GetRelativePath(root, f)).Where(p => !IsManifest(p))
                .Order(StringComparer.Ordinal).Select(p => PackagedFile.Of(files, root, p)),
        ]);
    }

    public byte[] ToBytes()
    {
        return JsonSerializer.SerializeToUtf8Bytes(this, PackageJson.Default.PackageManifest);
    }

    /// <summary>The first file below <paramref name="root" /> that is missing, unreadable or another one; null when all hold.</summary>
    internal string? FirstDamaged(IFiles files, string root)
    {
        return Files.Select(f => f.Problem(files, root)).FirstOrDefault(p => p is not null);
    }

    /// <summary>Why the manifest itself is not usable; null when it is.</summary>
    internal string? Problem()
    {
        if (Format != KnownFormat)
            return string.Create(CultureInfo.InvariantCulture, $"has format {Format}; this aghub reads format {KnownFormat}");
        if (!PackageVersion.IsValid(Version))
            return $"has the version '{Version}', which is not {PackageVersion.Form}";
        // the reader's JSON may hold a null in the list, whatever its type says
        if (Files.Count == 0 || Files.Any(f => f is null))
            return "names no file, or an empty one";
        if (Files.FirstOrDefault(f => !StaysInside(f.Path)) is { } outside)
            return $"names '{outside.Path}', which is not a file below the package";
        return Files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice
            ? $"names '{twice.Last().Path}' twice"
            : null;
    }

    /// <summary>
    ///     A relative path of plain names. Windows drops a name's trailing dots and spaces, so <c>.. </c> is a parent too; a
    ///     colon is a drive or a stream.
    /// </summary>
    private static bool StaysInside(string path)
    {
        return !IsManifest(path) && path.Split('/').All(name =>
            name.Length > 0 && name.TrimEnd('.', ' ').Length == name.Length && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static bool IsManifest(string path)
    {
        return string.Equals(path, FileName, StringComparison.OrdinalIgnoreCase);
    }
}

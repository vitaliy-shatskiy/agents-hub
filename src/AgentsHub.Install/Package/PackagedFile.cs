using System.Globalization;
using System.Security.Cryptography;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Package;

/// <summary>One file of a package.</summary>
/// <param name="Path">Relative to the package's root, <c>/</c> between its parts.</param>
/// <param name="Sha256">Hex, any case.</param>
public sealed record PackagedFile(string Path, long Size, string Sha256)
{
    /// <summary>The full path below <paramref name="root" />.</summary>
    public string In(string root)
    {
        return System.IO.Path.Join(root, Path.Replace('/', '\\'));
    }

    internal static PackagedFile Of(IFiles files, string root, string path)
    {
        var content = files.Read(System.IO.Path.Join(root, path));
        return new PackagedFile(path.Replace('\\', '/'), content.Length, Hash(content));
    }

    /// <summary>Null when the file below <paramref name="root" /> is this one; a file that cannot be read is a problem too.</summary>
    internal string? Problem(IFiles files, string root)
    {
        var full = In(root);
        try
        {
            if (files.Stat(full) is not { IsDirectory: false } facts)
                return $"{full} is missing";
            if (facts.Length != Size)
                return string.Create(CultureInfo.InvariantCulture, $"{full} has {facts.Length} bytes, not the {Size} the package names");
            return string.Equals(Hash(files.Read(full)), Sha256, StringComparison.OrdinalIgnoreCase)
                ? null
                : $"{full} is not the file of the package (its sha256 differs)";
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return $"{full} cannot be read ({e.GetBaseException().Message.Trim()})";
        }
    }

    private static string Hash(byte[] content)
    {
        return Convert.ToHexStringLower(SHA256.HashData(content));
    }
}

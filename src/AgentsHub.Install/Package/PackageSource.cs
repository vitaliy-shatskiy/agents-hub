using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Package;

/// <summary>A package whose files all held when the run started. Nothing is ever written into it.</summary>
/// <param name="Bytes">The manifest as read then: what the copy is checked against and gets as its own manifest.</param>
public sealed record PackageSource(string Root, PackageManifest Manifest, ReadOnlyMemory<byte> Bytes)
{
    /// <summary>
    ///     Copies the named files into the empty <paramref name="stage" />, and its manifest last, once the copies hold. Null
    ///     when done; else the first copy that is not the named file.
    /// </summary>
    internal string? CopyTo(IFiles files, string stage, CancellationToken ct)
    {
        foreach (var file in Manifest.Files)
        {
            ct.ThrowIfCancellationRequested();
            var target = file.In(stage);
            if (Path.GetDirectoryName(target) is { } parent && files.Stat(parent) is null)
                files.CreateDirectory(parent);
            files.Copy(file.In(Root), target);
        }

        if (Manifest.FirstDamaged(files, stage) is { } damaged)
            return $"{damaged}: the package {Root} changed while it was copied";
        files.WriteAtomic(Path.Join(stage, PackageManifest.FileName), Bytes.Span);
        return null;
    }
}

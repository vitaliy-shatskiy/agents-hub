using AgentsHub.Paths;

namespace AgentsHub.Install.Publish;

/// <summary>Full paths: a child is never started by a bare name.</summary>
public sealed record PublishTools(string Dotnet, string Pnpm)
{
    /// <summary>Searches only the PATH folders that are full paths.</summary>
    public static PublishToolsLookup Find(string? path, string? pathExt)
    {
        var dotnet = ExecutablePaths.OnPath("dotnet", path, pathExt);
        var pnpm = ExecutablePaths.OnPath("pnpm", path, pathExt);
        return (dotnet, pnpm) switch
        {
            (null, _) => new PublishToolsLookup(null, "dotnet not found on PATH: the publish needs the .NET SDK"),
            (_, null) => new PublishToolsLookup(null, "pnpm not found on PATH: the publish needs pnpm for the web build"),
            _ => new PublishToolsLookup(new PublishTools(dotnet, pnpm), null),
        };
    }
}

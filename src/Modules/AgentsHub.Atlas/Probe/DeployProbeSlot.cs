using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Atlas.Probe;

/// <summary>
/// The deployment probe's slot of an owner's push (D174), in the organisation of the repository whose install script
/// was read. One machine has one probe slot: a second such repository is noted, never probed into another organisation.
/// </summary>
public static class DeployProbeSlot
{
    public static string SourcePath(IDeployMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return "probe:" + machine.Name;
    }

    /// <summary>
    ///     The slot (null when no repository declares a readable install script) and notes about the probe.
    /// </summary>
    public static async Task<(AtlasSlot? Slot, IReadOnlyList<string> Notes)> BuildAsync(AtlasSources sources,
        AtlasSnapshot snapshot, IDeployMachine machine,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(machine);
        var notes = new List<string>();
        if (sources.Project.Options.InstallScript is not { } install || !sources.Project.IsRead)
            return (null, notes);
        var rel = install.Replace('\\', '/').TrimStart('/');
        var catalog = sources.Project.Catalog;
        AtlasSlot? slot = null;
        foreach (var tree in snapshot.Trees.Select(t => (Key: TextRefScan.NormalizePath(t.Path), t.OrgId))
                     .Where(t => t.Key is not null)
                     .OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            var repo = HarnessText.Norm(tree.Key!);
            var facts = catalog.For(repo);
            if (!facts.Scripts.TryGetValue(HarnessText.Norm(repo + "/" + rel), out var text))
                continue;
            if (slot is not null)
            {
                notes.Add(
                    $"deploy probe: {repo}/{rel}: not probed - this machine's probe slot holds another repository's install script");
                continue;
            }

            var decl = DeployScript.ParseInstall(text, rel,
                r => facts.Scripts.GetValueOrDefault(HarnessText.Norm(repo + "/" + r)), null,
                sources.Project.Options.PipeSetting);
            var rows = await DeployProbe.RunAsync(decl, machine, ct: ct).ConfigureAwait(false);
            slot = new AtlasSlot(tree.OrgId, DeployProbe.Origin, SourcePath(machine), [], [], Attrs: rows);
        }

        return (slot, notes);
    }
}
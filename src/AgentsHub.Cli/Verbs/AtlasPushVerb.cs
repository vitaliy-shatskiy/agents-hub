using System.CommandLine;
using System.Globalization;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Probe;
using AgentsHub.Cli.Machine;
using AgentsHub.Contracts;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>atlas push</c>: this process, as the owner's account, reads the Atlas's sources and sends them to the hub, whose
///     account reads none of them (spec 4.8). Without <c>--write</c> it prints the counts.
///     <c>sources.mcp.claudeJson</c> is never read: MCP server environments hold secrets. Exit 1 when a configuration,
///     catalog or file had a problem (the rest is still written), 2 when the snapshot is over one push's cap. The
///     deployment probe (D174) is read-only; no slot of a hub-owned origin is sent (D183).
/// </summary>
public static partial class AtlasPushVerb
{
    /// <summary>A write may take minutes: the hub writes one transaction per parsed file.</summary>
    public static readonly TimeSpan WriteDeadline = TimeSpan.FromMinutes(10);

    public static Command Push(Bind bind)
    {
        var config = new Option<string>("--config")
        { Description = "The landscape configuration file", Required = true };
        var roles = new Option<string>("--roles")
        { Description = "The roles file (default: the landscape's planned/roles.json beside the configuration)" };
        var org = new Option<string>("--harness-org")
        {
            Description =
                "The organisation of the harness nodes and of the landscape's repositories (default Personal)",
            DefaultValueFactory = _ => "Personal"
        };
        var home = new Option<string>("--home") { Description = "What ~ stands for (default: USERPROFILE)" };
        var largeDrop = new Option<bool>("--allow-large-drop")
        { Description = "Write even when the push drops more than half of the hub's Atlas edges" };
        var jsonCounts = new Option<bool>("--json-counts")
        { Description = "Dry run: print the snapshot's per-view counts as JSON, nothing else (the parity check)" };
        var command = new Command("push",
            "Owner only: reads the Atlas's sources as this account and sends them to the hub; without --write a dry run that prints the counts")
        {
            config, roles, org, home, largeDrop, jsonCounts
        };
        bind(command, false, run => RunAsync(run, new PushArgs(run.Value(config), run.Value(roles),
            run.Value(org) ?? "Personal", run.Value(home), run.Value(largeDrop), run.Value(jsonCounts))));
        return command;
    }

    private static async Task<int> RunAsync(Invocation run, PushArgs args)
    {
        if (args.JsonCounts && run.WriteFlag)
            throw new UsageException("--json-counts is a dry run: it does not go with --write");
        var map = ReadLandscape(run, args);
        var plan = await run.Memory.AtlasPushAsync(
            new AtlasPushRequest
            { Envelope = run.ReadEnvelope(), HarnessOrg = args.HarnessOrg, Format = AtlasPushLimits.Format }, run.Call);
        var push = await PrepareAsync(run, args, map, plan);
        if (args.JsonCounts)
            return await PrintViewCountsAsync(run, push);
        return run.WriteFlag ? await WriteAsync(run, push) : await PreviewAsync(run, push);
    }

    private static LandscapeMapping ReadLandscape(Invocation run, PushArgs args)
    {
        if (args.Config is not { Length: > 0 })
            throw new UsageException("--config is required: name the landscape configuration file");
        var configFile = run.FullPath(args.Config);
        var home = HomeOf(run, args.Home);
        var roles = args.Roles is { Length: > 0 } r ? run.FullPath(r) : null;
        try
        {
            return LandscapeConfig.Read(configFile, roles, home, run.Env);
        }
        catch (FormatException ex)
        {
            throw new UsageException(ex.Message);
        }
    }

    private static string HomeOf(Invocation run, string? option)
    {
        if (option is { Length: > 0 })
            return run.FullPath(option);
        return run.Env("USERPROFILE") is { Length: > 0 } profile
            ? profile
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private static async Task<Prepared> PrepareAsync(Invocation run, PushArgs args, LandscapeMapping map,
        AtlasPushReply plan)
    {
        // every configured repository, present or not: the snapshot reads those present and keeps the edges of the others
        var repos = plan.Repos.Select(x => new IndexRoot(x.Path, x.OrgId))
            .Concat(map.Repos.Select(p => new IndexRoot(p, plan.HarnessOrgId)))
            .DistinctBy(x => x.Path, PathKeys.Comparer)
            .ToList();
        var sources = await SourcesAsync(run, map, plan, repos);
        var probeNotes = new List<string>();
        var built = AtlasSnapshot.Build(sources, CancellationToken.None);
        var probed = await ProbeAsync(run, map, sources, built, probeNotes);
        // a session section the hub holds under the same stamp is sent as kept, not again
        var unchanged = AtlasSessions.Unchanged(probed, plan.SessionStamps);
        var (snapshot, request) = FitUnderCap(run, args.HarnessOrg, unchanged, probeNotes);
        request.AllowLargeDrop = args.AllowLargeDrop;
        // kept with the push's generation: what this snapshot could not read or found wrong, and its notes
        request.Problems = plan.Errors.Count + snapshot.Problems.Count + snapshot.Errors.Count;
        request.Notes = snapshot.Notes.Count;
        return new Prepared(snapshot, request, plan, map.Harness.McpConfigFiles ?? [], repos.Count, probeNotes);
    }

    private static async Task<AtlasSources> SourcesAsync(Invocation run, LandscapeMapping map, AtlasPushReply plan,
        List<IndexRoot> repos)
    {
        // session summaries name task ids by the hub's project keys: asked only when session texts are configured
        IReadOnlySet<string>? keys = map.Project.SessionSources is { Count: > 0 }
            ? (await run.Hub.ProjectsAsync(new ProjectsRequest { Envelope = run.ReadEnvelope() }, run.Call)).Projects
            .Select(p => p.Key).ToHashSet(StringComparer.Ordinal)
            : null;
        // files as git shows them, read with the owner's global excludes: an ignored scratch tree is no source
        return new AtlasSources(
            new AtlasOptions(map.Harness with { McpConfigFiles = [] }, map.Project, plan.HarnessOrgId, repos,
                map.Problems, keys),
            listing: new GitRepoFiles());
    }

    private static async Task<AtlasSnapshot> ProbeAsync(Invocation run, LandscapeMapping map, AtlasSources sources,
        AtlasSnapshot snapshot, List<string> notes)
    {
        if (!map.Probe || map.Project.InstallScript is null)
            return snapshot;
        var machine = run.DeployMachine is { } named ? named() : ThisPc();
        if (machine is null)
        {
            notes.Add("deploy probe: not run - this system has no probe (Windows only)");
        }
        else
        {
            var (slot, probed) = await DeployProbeSlot.BuildAsync(sources, snapshot, machine, CancellationToken.None);
            notes.AddRange(probed);
            if (slot is null && probed.Count == 0)
                notes.Add(
                    "deploy probe: not run - no repository of the push holds the install script the roles file names");
            if (slot is not null)
                snapshot = snapshot with { Slots = [.. snapshot.Slots, slot] };
        }

        return snapshot with { Notes = [.. snapshot.Notes, .. notes] };
    }

    private static IDeployMachine? ThisPc()
    {
        return OperatingSystem.IsWindows() ? new WindowsDeployMachine() : null;
    }

    private static (AtlasSnapshot Snapshot, AtlasPushRequest Request) FitUnderCap(Invocation run, string harnessOrg,
        AtlasSnapshot all, List<string> notes)
    {
        AtlasPushRequest Wire(AtlasSnapshot s)
        {
            return Encode(s, run.WriteFlag ? run.WriteEnvelope() : run.ReadEnvelope(), harnessOrg, run.WriteFlag);
        }

        var request = Wire(all);
        var sent = OverCap(request) is null ? 0 : AtlasSessions.Sent(all);
        if (sent <= 0)
            return (all, request);
        // over the cap: the oldest summaries wait, a tenth more each try, until the newest and the rest of the Atlas fit
        var snapshot = all;
        var waiting = 0;
        while (OverCap(request) is not null && waiting < sent)
        {
            waiting = Math.Min(sent, waiting + Math.Max(1, sent / 10));
            snapshot = AtlasSessions.KeepOldest(all, waiting);
            request = Wire(snapshot);
        }

        notes.Add(string.Create(CultureInfo.InvariantCulture,
            $"session summaries: {waiting} of {sent} changed sections not sent (the oldest) - the push would be over the cap; the next push sends them"));
        return (snapshot with { Notes = [.. snapshot.Notes, notes[^1]] }, request);
    }

    private sealed record PushArgs(
        string? Config,
        string? Roles,
        string HarnessOrg,
        string? Home,
        bool AllowLargeDrop,
        bool JsonCounts);
}

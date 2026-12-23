using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using MemorySeed;
using Microsoft.Extensions.DependencyInjection;

// MemorySeed <hub config arguments...> [--flip <path>]...: starts the hub core over the given database with no site port, creates the organisations and projects the memory roots name (an organisation named Personal is personal, any other is work), imports every configured root, flips each --flip directory, marks two facts stale, prints the counts and stops.
// A flip runs after a memory rescan (its gate), so the hub config needs Scheduling:Enabled. It refuses a --Hub:DataPath inside the installed hub's data folder and a run without its own --Hub:PipeName (SeedGuard).
const string PersonalOrg = "Personal";
var flips = new List<string>();
var hubArgs = new List<string>();
for (var i = 0; i < args.Length; i++)
    if (args[i] == "--flip")
    {
        if (i + 1 >= args.Length)
            return Usage("--flip needs a path");
        flips.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[++i])));
    }
    else
    {
        hubArgs.Add(args[i]);
    }

// before anything is opened or written
if (SeedGuard.Refusal(hubArgs, SeedGuard.InstalledDataDirs) is { } refusal)
    return Usage(refusal);

var app = AgentsHub.Core.Program.Build([.. hubArgs, "--Hub:SitePort=0"],
    b => b.Services.AddGraphQLServer().ModifyOptions(o => o.LazyInitialization = true));
await app.StartAsync();
try
{
    var ct = CancellationToken.None;
    var ubt = app.Services.GetRequiredService<IUbtService>();
    var roots = app.Services.GetRequiredService<MemoryConfig>().Roots;
    if (roots.Count == 0)
        return Usage("no Memory:Roots in the hub config arguments");

    var projects = (await ubt.ProjectsAsync(ct)).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var root in roots.Where(r => r.ProjectKey is not null && !projects.Contains(r.ProjectKey)))
    {
        var cls = root.Org == PersonalOrg ? DataClass.Personal : DataClass.Work;
        await ubt.AddProjectAsync(
            new NewProject(root.Org, cls, root.ProjectKey!, $"{root.ProjectKey} memory", root.RepoPath),
            ChangeContext.Owner, ct);
        projects.Add(root.ProjectKey!);
    }

    var orgs = (await ubt.OrgsAsync(ct)).Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
    foreach (var org in roots.Select(r => r.Org).Distinct(StringComparer.Ordinal).Where(o => !orgs.Contains(o)))
        await ubt.CreateOrgAsync(org, org == PersonalOrg ? DataClass.Personal : DataClass.Work, ChangeContext.Owner,
            ct);

    await app.Services.GetRequiredService<IMemoryImporter>()
        .ImportAsync(new MemoryImportOptions(roots, false) { Configured = roots }, ChangeContext.Owner, ct);

    var dirs = app.Services.GetRequiredService<IMemoryDirectories>();
    // a flip's gate: a successful memory rescan within its window (the back-flow's catch-up)
    if (flips.Count > 0)
    {
        var rescan = await app.Services.GetRequiredService<IHubJobs>()
            .RunNowAsync("memory-rescan", ChangeContext.Owner, ct);
        if (!rescan.Ok)
            throw new InvalidOperationException($"the memory rescan before the flips failed: {rescan.Detail}");
    }

    foreach (var dir in flips)
        await dirs.FlipAsync(dir, ChangeContext.Owner, ct);

    var memory = app.Services.GetRequiredService<IMemoryService>();
    var first = roots.First(r => r.ProjectKey is not null);
    var projectId = (await ubt.ProjectsAsync(ct))
        .Single(p => string.Equals(p.Key, first.ProjectKey, StringComparison.OrdinalIgnoreCase)).Id;
    var page = await memory.ListFactsAsync(new FactQuery(OrgScope.Project(projectId), Limit: 200), ct);
    var under = first.Path + Path.DirectorySeparatorChar;
    var stale = page.Facts.Where(f => f.Cards.Any(c => c.StartsWith(under, StringComparison.OrdinalIgnoreCase))).Take(2)
        .Select(f => f.Id).ToList();
    if (stale.Count < 2)
        throw new InvalidOperationException(
            $"{first.Path} holds {stale.Count} facts of project {first.ProjectKey} (the scope lists {page.Facts.Count}, first card {(page.Facts.Count > 0 && page.Facts[0].Cards.Count > 0 ? page.Facts[0].Cards[0] : "none")}); the seed marks two stale");
    await memory.MarkStaleAsync(stale, "seed: marked stale for the web smoke", ChangeContext.Owner, ct);

    var listed = await dirs.ListAsync(ct);
    await Console.Out.WriteLineAsync(
        $"roots {roots.Count}, directories {listed.Count}, cards {listed.Sum(d => d.Cards)}, flipped {listed.Count(d => d.State == DirectoryState.Flipped)}, stale {stale.Count}");
}
finally
{
    await app.StopAsync();
    await app.DisposeAsync();
}

return 0;

static int Usage(string why)
{
    Console.Error.WriteLine($"MemorySeed: {why}");
    Console.Error.WriteLine(
        "usage: MemorySeed <hub config arguments...> --Hub:DataPath=<test database> --Hub:PipeName=<test pipe> [--flip <path>]...");
    return 2;
}
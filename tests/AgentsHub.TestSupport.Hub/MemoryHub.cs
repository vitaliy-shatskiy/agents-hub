using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Memory.Import;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.TestSupport;

/// <summary>
/// A Development hub with Memory on, its personal and work memory roots in temp folders holding the named card fixtures (all invented), and a signed-in site session.
/// Organisation <c>Personal</c> with project <c>DM</c> and the root <c>personal</c> (repository <c>personal-repo</c>); organisation <c>Acme</c> (work) with project <c>WK</c> and the root <c>work</c> (repository <c>work-repo</c>).
/// </summary>
public sealed class MemoryHub : IAsyncDisposable
{
    public const string PersonalOrg = "Personal", WorkOrg = "Acme", PersonalProject = "DM", WorkProject = "WK";

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-memhub-").FullName;

    private MemoryHub()
    {
    }

    public LiveHubFixture Hub { get; private set; } = null!;

    public SiteSession Site { get; private set; } = null!;

    public IServiceProvider Services => Hub.App.Services;

    /// <summary>The fixtures folder: the invented cards of <c>AgentsHub.Memory.Tests/Fixtures</c>.</summary>
    public static string FixturesDirectory =>
        Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Memory.Tests", "Fixtures");

    public async ValueTask DisposeAsync()
    {
        Site?.Dispose();
        if (Hub is not null)
            await Hub.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    /// <summary>
    ///     A folder of this hub: <c>personal</c>, <c>work</c> (the memory roots), <c>personal-repo</c>, <c>work-repo</c>
    ///     (their
    ///     repositories), or any other name (created on first use).
    /// </summary>
    public string Root(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
    }

    public static Task<MemoryHub> StartAsync(params string[] fixtures)
    {
        return StartAsync(new MemoryHubOptions(), fixtures);
    }

    /// <param name="options">
    ///     More config and services; <see cref="MemoryHubOptions.Memory" /> false starts a hub with Memory off (no
    ///     root, no import).
    /// </param>
    /// <param name="fixtures">
    ///     Fixture file names, copied byte for byte into the personal root; a name written <c>work/&lt;name&gt;</c>
    ///     goes into the work root.
    /// </param>
    public static async Task<MemoryHub> StartAsync(MemoryHubOptions options, params string[] fixtures)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(fixtures);
        var hub = new MemoryHub();
        try
        {
            await hub.StartCoreAsync(options, fixtures);
            return hub;
        }
        catch
        {
            await hub.DisposeAsync();
            throw;
        }
    }

    private async Task StartCoreAsync(MemoryHubOptions options, string[] fixtures)
    {
        var ct = CancellationToken.None;
        var (personal, work) = (Root("personal"), Root("work"));
        var (personalRepo, workRepo) = (Root("personal-repo"), Root("work-repo"));
        foreach (var name in fixtures)
        {
            var (dir, file) = name.StartsWith("work/", StringComparison.Ordinal)
                ? (work, name["work/".Length..])
                : (personal, name);
            File.Copy(Path.Combine(FixturesDirectory, file), Path.Combine(dir, Path.GetFileName(file)));
        }

        foreach (var (dir, cards) in options.Cards)
            foreach (var (file, text) in cards)
                await File.WriteAllTextAsync(Path.Combine(Root(dir), file), text, ct);
        options.BeforeStart?.Invoke(this);
        List<string> args = options.Memory
            ?
            [
                "--Memory:Enabled=true", "--Graph:Enabled=true",
                $"--Memory:Roots:0:Path={personal}", $"--Memory:Roots:0:Org={PersonalOrg}",
                $"--Memory:Roots:0:ProjectKey={PersonalProject}",
                $"--Memory:Roots:0:RepoPath={personalRepo}",
                $"--Memory:Roots:1:Path={work}", $"--Memory:Roots:1:Org={WorkOrg}",
                $"--Memory:Roots:1:ProjectKey={WorkProject}",
                $"--Memory:Roots:1:RepoPath={workRepo}"
            ]
            : [];
        for (var i = 0; options.Memory && i < options.ExtraRoots.Count; i++)
        {
            var extra = options.ExtraRoots[i];
            var n = i + 2;
            args.Add($"--Memory:Roots:{n}:Path={ConfiguredPath(extra)}");
            args.Add($"--Memory:Roots:{n}:Org={extra.Org}");
            if (extra.Project is { } key)
                args.Add($"--Memory:Roots:{n}:ProjectKey={key}");
        }

        args.AddRange(options.Args);
        Hub = await LiveHubFixture.StartAsync(environment: "Development", args: args, configure: b =>
        {
            options.Configure?.Invoke(b);
            if (options.Memory)
                FirstRescan.Watch(b.Services);
        });
        // before any organisation exists: later that rescan would import a root the test leaves out
        if (options.Memory)
            await FirstRescan.EndedAsync(Services);
        var ubt = Services.GetRequiredService<IUbtService>();
        await ubt.AddProjectAsync(
            new NewProject(PersonalOrg, DataClass.Personal, PersonalProject, "Demo Project", personalRepo),
            ChangeContext.Owner, ct);
        await ubt.AddProjectAsync(new NewProject(WorkOrg, DataClass.Work, WorkProject, "Work project", workRepo),
            ChangeContext.Owner, ct);
        foreach (var project in options.Projects)
            await ubt.AddProjectAsync(project, ChangeContext.Owner, ct);
        if (options.Memory)
        {
            var roots = Services.GetRequiredService<MemoryConfig>().Roots;
            // a root an option leaves out stays "not imported"
            var skipped = options.ExtraRoots.Where(r => !r.Import).Select(r =>
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(ConfiguredPath(r))))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            await Services.GetRequiredService<IMemoryImporter>().ImportAsync(
                new MemoryImportOptions([.. roots.Where(r => !skipped.Contains(r.Path))], false) { Configured = roots },
                ChangeContext.Owner, ct);
        }

        Site = await SiteSession.SignInAsync(Hub);
    }

    public string ConfiguredPath(ExtraRoot extra)
    {
        ArgumentNullException.ThrowIfNull(extra);
        var folder = Path.Combine(_root, extra.Folder);
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);
        return extra.Configured?.Invoke(folder) ?? folder;
    }

    public async Task<string> StepUpAsync(string action, string subject, SiteSession? session = null)
    {
        session ??= Site;
        var target = $"\"action\":{JsonSerializer.Serialize(action)},\"subject\":{JsonSerializer.Serialize(subject)}";
        using var ask = Hub.Post("/auth/stepup/options", $"{{{target}}}");
        using var options = await session.Http.SendAsync(ask);
        if (options.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"step-up options answered {options.StatusCode}");
        var assertion = session.Passkey.CreateAssertion(await options.Content.ReadAsStringAsync(), Hub.Origin);
        using var complete = Hub.Post("/auth/stepup/complete", $"{{{target},\"credential\":{assertion}}}");
        using var done = await session.Http.SendAsync(complete);
        if (done.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"step-up completion answered {done.StatusCode}");
        return JsonNode.Parse(await done.Content.ReadAsStringAsync())?["grant"]?.GetValue<string>() ??
               throw new InvalidOperationException("no grant");
    }

    public Task<JsonNode?> QueryAsync(string query, object? variables = null)
    {
        return Site.QueryAsync(query, variables);
    }
}

public sealed class MemoryHubOptions
{
    public bool Memory { get; init; } = true;

    public IReadOnlyList<string> Args { get; init; } = [];

    public Action<WebApplicationBuilder>? Configure { get; init; }

    public IReadOnlyList<NewProject> Projects { get; init; } = [];

    /// <summary>More memory roots (config indexes 2 on), each a folder of the hub's.</summary>
    public IReadOnlyList<ExtraRoot> ExtraRoots { get; init; } = [];

    /// <summary>Runs once the folders exist, before the hub starts (a junction, a file to place).</summary>
    public Action<MemoryHub>? BeforeStart { get; init; }

    /// <summary>
    ///     Cards written before the import: a folder of the hub's (a root: <c>personal</c>, <c>work</c> or an extra root's) to
    ///     (file
    ///     name, text).
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(string File, string Text)>> Cards { get; init; } =
        new Dictionary<string, IReadOnlyList<(string File, string Text)>>();
}

/// <summary>
///     A memory root beyond the hub's two: its folder under the hub's, its organisation and project, whether the start
///     imports it,
///     and the path the machine config names it by (another spelling of the folder, a junction to it), the folder's own
///     when null.
/// </summary>
public sealed record ExtraRoot(
    string Folder,
    string Org,
    string? Project = null,
    bool Import = true,
    Func<string, string>? Configured = null);
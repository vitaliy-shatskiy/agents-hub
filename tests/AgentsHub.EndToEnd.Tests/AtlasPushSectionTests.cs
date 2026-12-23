using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Graph;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A session's sections follow their root's organisation. Skipped where there is no Windows named pipe.</summary>
public sealed class AtlasPushSectionTests : AtlasPushTestBase
{
    [Fact]
    public async Task Push_ASectionNamingAWorkTerm_FoundOnlyWithItsOrganisation_UnchangedSectionsNotSentAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await using var hub = await TestHub.StartAsync(args: [.. TestHub.AllFeatures, "--Memory:WorkTerms:Contoso=Acme"]);
        await hub.SeedAsync();
        await hub.Client.ProjectAddAsync(
            new ProjectAddRequest
            { Envelope = TestHub.Owner, Key = "WK", Name = "Client work", Org = "Acme", Work = true },
            cancellationToken: TestContext.Current.CancellationToken);
        Write("repo/docs/reports/2026-10-15-autonomous-run-e2e.md",
            "# Run e2e\n## Decisions\n- D1. Vaillant over Baxi: the quieter pump won.\n## Client\n- Vaillant over Baxi for the contoso site too.\n");
        Write("landscape/landscape.config.local.json", """
                                                       {
                                                         "sources": { "hooks": { "settings": false }, "rules": { "registry": false }, "mcp": { "claudeJson": false } },
                                                         "project": { "root": "../repo", "roles": false, "sessions": [ "../repo/docs/reports/*-autonomous-run-*.md" ] }
                                                       }
                                                       """);
        var push = $"atlas push --config \"{Config}\" --home \"{Home}\" --write";

        var first = await AghubAsync(hub, push);
        var personal = await AghubAsync(hub, "find \"Vaillant over Baxi\" --all-projects");
        var work = await AghubAsync(hub, "find \"Vaillant over Baxi\" --org Acme");
        var again = await AghubAsync(hub, push);

        Assert.True(first.Exit == 0, first.Out + first.Error);
        var path = PathKeys.Canonical(Path.Combine(Tmp, "repo", "docs", "reports", "2026-10-15-autonomous-run-e2e.md"));
        Assert.True(personal.Exit == 0, personal.Out + personal.Error);
        Assert.Contains($"\"{path}#1\"", personal.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("contoso", personal.Out, StringComparison.OrdinalIgnoreCase);
        Assert.True(work.Exit == 0, work.Out + work.Error);
        Assert.Contains($"\"{path}#2\"", work.Out, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{path}#1\"", work.Out, StringComparison.Ordinal);

        // the second push sends both sections as kept: two slots fewer written, nothing dropped
        static int Written(string o)
        {
            return int.Parse(Regex.Match(o, @"written: (\d+) slots").Groups[1].Value,
                CultureInfo.InvariantCulture);
        }

        Assert.True(again.Exit == 0, again.Out + again.Error);
        Assert.Equal(Written(first.Out) - 2, Written(again.Out));
        Assert.Matches(@"written: \d+ slots, \+0/-0 edges, 0 slots dropped", again.Out);
    }

    [Fact]
    public async Task Push_ARootMovedToWork_ItsUnchangedSectionsMoveToo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        var repo = Path.Combine(Tmp, "repo");
        var memory = Path.Combine(Tmp, "memory");
        Directory.CreateDirectory(memory);

        string[] Root(string org)
        {
            return
            [
                .. TestHub.AllFeatures, $"--Memory:Roots:0:Path={memory}", $"--Memory:Roots:0:Org={org}",
                $"--Memory:Roots:0:RepoPath={repo}"
            ];
        }

        Write("repo/docs/reports/2026-10-15-autonomous-run-e2e.md",
            "# Run e2e\n## Decisions\n- D1. Vaillant over Baxi: the quieter pump won.\n");
        Write("landscape/landscape.config.local.json", """
                                                       {
                                                         "sources": { "hooks": { "settings": false }, "rules": { "registry": false }, "mcp": { "claudeJson": false } },
                                                         "project": { "root": "../repo", "roles": false, "sessions": [ "../repo/docs/reports/*-autonomous-run-*.md" ] }
                                                       }
                                                       """);
        var push = $"atlas push --config \"{Config}\" --home \"{Home}\" --write";
        var section =
            $"\"{PathKeys.Canonical(Path.Combine(repo, "docs", "reports", "2026-10-15-autonomous-run-e2e.md"))}#1\"";
        string copy;
        await using (var personalHub = await TestHub.StartAsync(args: Root("Personal")))
        {
            await personalHub.SeedAsync();
            await personalHub.Client.ProjectAddAsync(
                new ProjectAddRequest
                { Envelope = TestHub.Owner, Key = "WK", Name = "Client work", Org = "Acme", Work = true },
                cancellationToken: TestContext.Current.CancellationToken);
            var first = await AghubAsync(personalHub, push);
            var found = await AghubAsync(personalHub, "find \"Vaillant over Baxi\" --all-projects");
            Assert.True(first.Exit == 0, first.Out + first.Error);
            Assert.Contains(section, found.Out, StringComparison.Ordinal);
            // the backup copy is deleted with its hub: the second hub starts on a file of its own
            copy = Path.Combine(Tmp, "moved-start.db");
            File.Copy(personalHub.CopyTo(Path.Combine(Tmp, "moved.db")), copy);
        }

        // the same repository, now configured under the work organisation: the section's text is unchanged, its stamp too
        await using var acmeHub = await TestHub.StartAsync(dataPath: copy, args: Root("Acme"));
        var again = await AghubAsync(acmeHub, push);
        var personal = await AghubAsync(acmeHub, "find \"Vaillant over Baxi\" --all-projects");
        var work = await AghubAsync(acmeHub, "find \"Vaillant over Baxi\" --org Acme");

        Assert.True(again.Exit == 0, again.Out + again.Error);
        Assert.DoesNotContain(section, personal.Out, StringComparison.Ordinal);
        Assert.Contains(section, work.Out, StringComparison.Ordinal);
    }
}

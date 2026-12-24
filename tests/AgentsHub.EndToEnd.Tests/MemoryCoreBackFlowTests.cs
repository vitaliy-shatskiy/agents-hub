using AgentsHub.Memory.BackFlow;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The round trip lists what differs; the flip is the owner's and refused while anything differs; after it a hub
///     change reaches the file and the hub's own write comes back as nothing.
/// </summary>
public sealed class MemoryCoreBackFlowTests : MemoryCoreTestBase
{
    private string Etiquette_md => Path.Combine(MemoryDir, "build-etiquette.md");

    /// <summary>A flip needs one memory-rescan run by the scheduler.</summary>
    private static async Task RescanRunsAsync(IServiceProvider s)
    {
        await Scheduler(s).StartAsync(TestContext.Current.CancellationToken);
        var jobs = s.GetRequiredService<IHubJobs>();
        Assert.True((await jobs.RunNowAsync(MemoryRescanJob.JobKind, ChangeContext.Owner,
            TestContext.Current.CancellationToken)).Ok);
    }

    [Fact]
    public async Task MemoryFlip_Refused_ListsDifferences()
    {
        var s = await StartAsync();
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        await File.AppendAllTextAsync(Etiquette_md, "\nA line the hub has not read.\n", Ct);

        var trip = await m.RoundTrip(new RoundTripRequest { Envelope = AgentAt(Repo), Directory = MemoryDir }, Call());
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            m.Flip(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call()));

        Assert.Equal((1, 2, 1), (trip.Directories, trip.Files, trip.Equal));
        Assert.Contains(trip.Differences, d => d.StartsWith(Etiquette_md, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("not ready to flip", refused.Message, StringComparison.Ordinal);
        Assert.Contains("build-etiquette.md", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MemoryFlip_NotTheOwner_Refused()
    {
        var s = await StartAsync(new FixedCaller());
        var m = Memory(s);
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            m.Flip(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call()));
        Assert.Contains("only the owner flips", refused.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() =>
            m.Unflip(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call()));
        // every directory's state is the owner's view; one named directory's is any caller's (the installer asks it)
        var all = await Assert.ThrowsAsync<RefusedException>(() =>
            m.FlipState(new FlipRequest { Envelope = Owner }, Call()));
        Assert.Contains("only the owner lists every memory directory's state", all.Message, StringComparison.Ordinal);
        await m.FlipState(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call());
    }

    /// <summary>The flip state is found by the configured path and by the real one.</summary>
    [Fact]
    public async Task FlipState_ARootConfiguredThroughALink_MatchesItsPathAndItsRealPath()
    {
        var link = Path.Combine(Root, "memory-link");
        Directory.CreateDirectory(MemoryDir);
        try
        {
            Directory.CreateSymbolicLink(link, MemoryDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"symbolic links cannot be created here ({ex.Message})");
        }

        var s = await StartAsync(extra: new Dictionary<string, string?>(StringComparer.Ordinal) { ["Memory:Roots:0:Path"] = link });
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());

        var byLink = await m.FlipState(new FlipRequest { Envelope = AgentAt(Repo), Directory = link }, Call());
        var byReal = await m.FlipState(new FlipRequest { Envelope = AgentAt(Repo), Directory = MemoryDir }, Call());

        Assert.Equal("shadow", Assert.Single(byLink.Directories).State);
        Assert.Equal("shadow", Assert.Single(byReal.Directories).State);
    }

    [Fact]
    public async Task Flipped_AHubWrite_ReachesTheFile_ComesBackAsItsOwn_UnflipTouchesNoFile()
    {
        var s = await StartAsync();
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        var source = await File.ReadAllTextAsync(Etiquette_md, Ct);
        var fact = (await m.FactList(new FactListRequest { Envelope = AgentAt(Repo) }, Call())).Facts.Single();

        // the shadow phase: the hub refuses the write and the file stays the truth
        await Assert.ThrowsAsync<RefusedException>(() => m.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = AgentAt(Repo), Fact = fact.DisplayId, ExpectedRevision = fact.Revision,
                Text = "Run builds with nice -n 10."
            }, Call()));
        // no flip without the scheduler running the periodic rescan, and the refusal names the fix
        var noRescan = await Assert.ThrowsAsync<RefusedException>(() =>
            m.Flip(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call()));
        Assert.Contains("scheduler is not running", noRescan.Message, StringComparison.Ordinal);
        Assert.Contains("aghub install restart", noRescan.Message, StringComparison.Ordinal);
        await RescanRunsAsync(s);
        Assert.Equal("flipped",
            (await m.Flip(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call())).State);
        // any caller reads the state; the directory is matched with its case changed and a trailing separator
        var state = await m.FlipState(
            new FlipRequest
            { Envelope = AgentAt(Repo), Directory = MemoryDir.ToUpperInvariant() + Path.DirectorySeparatorChar },
            Call());
        Assert.Equal("flipped", Assert.Single(state.Directories).State);
        Assert.Empty(
            (await m.FlipState(
                new FlipRequest { Envelope = AgentAt(Repo), Directory = Path.Combine(Root, "elsewhere") }, Call()))
            .Directories);

        await m.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = AgentAt(Repo), Fact = fact.DisplayId, ExpectedRevision = fact.Revision,
                Text = "Run builds with nice -n 10."
            }, Call());

        var written = await File.ReadAllTextAsync(Etiquette_md, Ct);
        Assert.Equal(source.Replace(fact.Text, "Run builds with nice -n 10.", StringComparison.Ordinal), written);
        var own = await m.FileChanged(new FileChangedRequest { Envelope = AgentAt(Repo), Path = Etiquette_md }, Call());
        Assert.True(own.OwnWrite);

        // an edit of the file flows back
        await File.WriteAllTextAsync(Etiquette_md,
            written.Replace("nice -n 10", "nice -n 15", StringComparison.Ordinal), Ct);
        var edit = await m.FileChanged(new FileChangedRequest { Envelope = AgentAt(Repo), Path = Etiquette_md },
            Call());
        Assert.Equal((false, 1), (edit.OwnWrite, edit.Updated));
        Assert.Equal("Run builds with nice -n 15.",
            (await m.FactList(new FactListRequest { Envelope = AgentAt(Repo) }, Call())).Facts.Single().Text);
        Assert.Empty((await m.MemoryConflicts(new MemoryConflictsRequest { Envelope = AgentAt(Repo) }, Call()))
            .Conflicts);

        var bytes = await File.ReadAllBytesAsync(Etiquette_md, Ct);
        Assert.Equal("shadow",
            (await m.Unflip(new FlipRequest { Envelope = Owner, Directory = MemoryDir }, Call())).State);
        Assert.Equal("shadow",
            Assert.Single((await m.FlipState(new FlipRequest { Envelope = AgentAt(Repo), Directory = MemoryDir },
                Call())).Directories).State);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Etiquette_md, Ct));
    }
}

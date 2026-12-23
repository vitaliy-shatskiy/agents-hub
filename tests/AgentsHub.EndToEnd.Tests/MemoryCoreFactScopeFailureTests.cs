using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Fails closed: when the caller's scope cannot be read, no fact answer is built; a write reads the scope before it
///     commits, so a failed read never fails a write already made.
/// </summary>
public sealed class MemoryCoreFactScopeFailureTests : MemoryCoreTestBase
{
    private static readonly string[] Writes =
    [
        nameof(IMemoryService.AddFactAsync), nameof(IMemoryService.UpdateFactAsync),
        nameof(IMemoryService.MergeFactsAsync)
    ];

    private CountingProxy<IMemoryService>? _memory;

    [Fact]
    public async Task FactShow_ScopeReadFails_NoAnswer()
    {
        var s = await StartAsync(configure: services => _memory = CountingProxy.Replace<IMemoryService>(services));
        var m = Memory(s);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        var fact = (await m.FactList(new FactListRequest { Envelope = AgentAt(Repo) }, Call())).Facts.Single();
        var reason = $"{CardFingerprinter.NodeKey(fact.Cards.Single())} changed";
        await s.GetRequiredService<IMemoryService>().MarkStaleAsync([fact.Id], reason, ChangeContext.Hub, Ct);
        var show = new FactShowRequest { Envelope = AgentAt(Repo), Fact = fact.DisplayId };
        // positive control: the project's own card is named while the scope reads
        Assert.Equal(reason, (await m.FactShow(show, Call())).Fact.StaleReason);

        FailScopeReads(afterAWrite: false);

        await Assert.ThrowsAsync<IOException>(() => m.FactShow(show, Call()));
        await Assert.ThrowsAsync<IOException>(() =>
            m.FactList(new FactListRequest { Envelope = AgentAt(Repo), StaleOnly = true }, Call()));
    }

    [Fact]
    public async Task FactAdd_ScopeReadFailsBeforeTheWrite_ErrorAndNothingWritten_AfterIt_Acknowledged()
    {
        var m = await StartWithAProxyAsync();
        var add = new FactAddRequest
        { Envelope = AgentAt(Repo), Type = "project", Text = "The release train leaves Mondays." };

        FailScopeReads(afterAWrite: false);
        await Assert.ThrowsAsync<IOException>(() => m.FactAdd(add, Call()));
        _memory!.Fault = null;
        Assert.Equal(0, await CountAsync(m, add.Text));
        FailScopeReads(afterAWrite: true);
        var added = (await m.FactAdd(add, Call())).Fact;

        Assert.Equal(add.Text, added.Text);
        _memory.Fault = null;
        Assert.Equal(1, await CountAsync(m, add.Text));
    }

    [Fact]
    public async Task FactUpdate_ScopeReadFailsBeforeTheWrite_ErrorAndNothingWritten_AfterIt_Acknowledged()
    {
        var m = await StartWithAProxyAsync();
        var fact = await AddAsync(m, "The staging box reboots nightly.");
        var update = new FactUpdateRequest
        {
            Envelope = AgentAt(Repo), Fact = fact.DisplayId, ExpectedRevision = fact.Revision,
            Text = "The staging box reboots weekly."
        };

        FailScopeReads(afterAWrite: false);
        await Assert.ThrowsAsync<IOException>(() => m.FactUpdate(update, Call()));
        _memory!.Fault = null;
        Assert.Equal(fact.Revision, (await ShowAsync(m, fact.DisplayId)).Revision);
        FailScopeReads(afterAWrite: true);
        var updated = (await m.FactUpdate(update, Call())).Fact;

        Assert.Equal(update.Text, updated.Text);
    }

    [Fact]
    public async Task FactMerge_ScopeReadFailsBeforeTheWrite_ErrorAndNothingWritten_AfterIt_Acknowledged()
    {
        var m = await StartWithAProxyAsync();
        var keep = await AddAsync(m, "Invoices go out on the first.");
        var drop = await AddAsync(m, "Payroll closes on the twentieth.");
        var merge = new FactMergeRequest { Envelope = Owner, Keep = keep.DisplayId, Drop = drop.DisplayId };

        FailScopeReads(afterAWrite: false);
        await Assert.ThrowsAsync<IOException>(() => m.FactMerge(merge, Call()));
        _memory!.Fault = null;
        Assert.False((await ShowAsync(m, drop.DisplayId)).HasMergedIntoId);
        FailScopeReads(afterAWrite: true);
        var kept = (await m.FactMerge(merge, Call())).Kept;

        Assert.Equal(keep.Id, kept.Id);
    }

    [Fact]
    public async Task FactAnswer_OneMetadataReadEach()
    {
        CountingProxy<IUbtService>? ubt = null;
        var s = await StartAsync(configure: services => ubt = CountingProxy.Replace<IUbtService>(services));
        ubt!.Reset();

        await FactAnswer.ForAsync(OrgScope.ForProject(null), s.GetRequiredService<IUbtService>(), s, Ct);

        Assert.Equal(1, ubt[nameof(IUbtService.OrgsAsync)]);
        Assert.Equal(1, ubt[nameof(IUbtService.ProjectsAsync)]);
    }

    private async Task<MemoryGrpcService> StartWithAProxyAsync()
    {
        return Memory(await StartAsync(configure: services =>
            _memory = CountingProxy.Replace<IMemoryService>(services)));
    }

    /// <summary>With <paramref name="afterAWrite" /> the scope reads throw only once a write reached the memory service.</summary>
    private void FailScopeReads(bool afterAWrite)
    {
        var memory = _memory!;
        memory.Reset();
        memory.Fault = method =>
            string.Equals(method.Name, nameof(IMemoryService.SiteCardSetAsync), StringComparison.Ordinal) &&
            (!afterAWrite || Writes.Any(w => memory[w] > 0))
                ? new IOException("the scope read failed")
                : null;
    }

    private async Task<FactInfo> AddAsync(MemoryGrpcService m, string text)
    {
        return (await m.FactAdd(new FactAddRequest { Envelope = AgentAt(Repo), Type = "project", Text = text },
            Call())).Fact;
    }

    private async Task<FactInfo> ShowAsync(MemoryGrpcService m, string displayId)
    {
        return (await m.FactShow(new FactShowRequest { Envelope = AgentAt(Repo), Fact = displayId }, Call())).Fact;
    }

    private async Task<int> CountAsync(MemoryGrpcService m, string text)
    {
        return (await m.FactList(new FactListRequest { Envelope = AgentAt(Repo) }, Call())).Facts
            .Count(f => string.Equals(f.Text, text, StringComparison.Ordinal));
    }
}

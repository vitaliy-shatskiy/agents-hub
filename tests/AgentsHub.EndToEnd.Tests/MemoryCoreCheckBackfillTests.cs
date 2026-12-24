using System.Text.Json;
using Grpc.Core;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A fact with one cited file gets file-exists; the backfill write is the owner's by the transport.</summary>
public sealed class MemoryCoreCheckBackfillTests : MemoryCoreTestBase
{
    [Fact]
    public async Task DefaultChecks_FactAddAndImportGetThem_BackfillCountsWriteOwnerOnly()
    {
        var caller = new FixedCaller { Owner = true };
        var s = await StartAsync(caller);
        var m = Memory(s);
        var cited = Path.Combine(Repo, "gate.ps1");
        await File.WriteAllTextAsync(cited, "x", Ct);
        await File.WriteAllTextAsync(Path.Combine(MemoryDir, "gates.md"),
            $"---\nname: gates\ndescription: gates\nmetadata:\n  type: feedback\n---\n\nThe gate is `{cited}`.\n", Ct);
        await File.AppendAllTextAsync(Path.Combine(MemoryDir, "MEMORY.md"), "- [Gates](gates.md) - gates\n", Ct);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        var added = await m.FactAdd(
            new FactAddRequest { Envelope = Owner, Type = "project", Text = $"Its twin is `{cited}`, run it first." },
            Call());

        var imported = Assert.Single((await m.FactList(new FactListRequest { Envelope = Owner }, Call())).Facts,
            f => f.Text.StartsWith("The gate", StringComparison.Ordinal));
        var args = JsonSerializer.Serialize(new { path = cited });
        Assert.Equal(("file-exists", args), (imported.CheckId, imported.CheckArgs));
        Assert.Equal(("file-exists", args), (added.Fact.CheckId, added.Fact.CheckArgs));

        var dry = await m.BackfillChecks(new BackfillChecksRequest { Envelope = Owner }, Call());
        Assert.Equal((false, 0, 0), (dry.Written, dry.FileExists, dry.Assigned));
        Assert.Equal(dry.Facts, dry.Skipped.Sum(x => x.Count)); // every fact without a check is skipped for a reason

        caller.Owner = false;
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new BackfillChecksRequest { Envelope = Owner, Write = true }, m.BackfillChecks));
        Assert.Equal(StatusCode.FailedPrecondition, refused.StatusCode);
        caller.Owner = true;
        var done = await m.BackfillChecks(new BackfillChecksRequest { Envelope = Owner, Write = true }, Call());
        Assert.Equal((true, 0), (done.Written, done.Assigned));
    }
}

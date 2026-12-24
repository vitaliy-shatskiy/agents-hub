using static AgentsHub.EndToEnd.Tests.GraphqlFactMutationKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A hub and card file conflict resolved either way, and a hand edit of a shadow card read in.</summary>
public sealed class GraphqlFactMutationConflictTests
{
    [Fact]
    public async Task ResolveConflict_KeepFile_UseDatabase()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        var (id, revision, _, file) = await BothSidesAsync(h);

        Assert.Equal("REFUSED", Code(await h.QueryAsync(Resolve, new { id, k = "RETIRE_AGAIN", r = revision })));
        Assert.Equal("CONFLICT", Code(await h.QueryAsync(Resolve, new { id, k = "FILE", r = revision + 1 })));
        var body = await h.QueryAsync(Resolve, new { id, k = "FILE", r = revision });

        NoErrors(body);
        Assert.Equal(file.DisplayId, body!["data"]!["resolveConflict"]!["fact"]!["displayId"]!.GetValue<string>());
        Assert.Empty(
            (await h.QueryAsync("query { memoryConflicts(scope: { project: \"DM\" }) { id } }"))!["data"]![
                "memoryConflicts"]!.AsArray());
        Assert.Equal("REFUSED", Code(await h.QueryAsync(Resolve, new { id, k = "DATABASE", r = revision + 1 })));
    }

    [Fact]
    public async Task ResolveConflict_UseDatabase_FlippedCard_FileRewritten()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        var (id, revision, hub, _) = await BothSidesAsync(h);

        var body = await h.QueryAsync(Resolve, new { id, k = "DATABASE", r = revision });

        NoErrors(body);
        var resolution = body!["data"]!["resolveConflict"]!;
        Assert.Equal(hub.Text, resolution["fact"]!["text"]!.GetValue<string>());
        Assert.Empty(resolution["notWritten"]!.AsArray());
        Assert.Contains(hub.Text, await File.ReadAllTextAsync(KettlePath(h), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadCardFile_TakesHandEditIn()
    {
        await using var h = await MemoryHub.StartAsync(KettleCard());
        var card = await CardIdAsync(h, "kettle");
        await File.WriteAllTextAsync(KettlePath(h),
            Kettle.Replace("in the kitchen", "in the pantry", StringComparison.Ordinal), Ct);

        var body = await h.QueryAsync(ReadCard, new { c = card });

        NoErrors(body);
        var read = body!["data"]!["readCardFile"]!;
        Assert.True(read["changed"]!.GetValue<bool>());
        Assert.True(read["file"]!["equal"]!.GetValue<bool>());
        Assert.Equal(["The kettle is in the pantry."],
            read["file"]!["spans"]!.AsArray().Select(s => s!["fact"]!["text"]!.GetValue<string>()));
    }
}

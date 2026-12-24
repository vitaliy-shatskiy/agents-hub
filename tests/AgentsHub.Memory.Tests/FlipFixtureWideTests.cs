using System.Text;

namespace AgentsHub.Memory.Tests;

public sealed class FlipFixtureWideTests(FixtureWorld world)
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task GeneratedFiles_KeepCardShape()
    {
        var names = FixtureWorld.Names(false);
        await using var h = await world.CloneAsync(false);
        var before = names.ToDictionary(n => n, n => File.ReadAllBytes(h.PathOf(n)), StringComparer.Ordinal);
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.True(trip.IsClean,
            string.Join("; ", trip.Differences.Select(MemoryDirectories.Line).Concat(trip.Unreadable)));
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        var pass = await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None);
        Assert.Equal((true, 0), (pass.Flipped, pass.Written));
        Assert.Empty(pass.Skipped);
        foreach (var (name, bytes) in before)
        {
            Assert.Equal(bytes, File.ReadAllBytes(h.PathOf(name)));
            Assert.Equal(Encoding.UTF8.GetString(bytes), await h.RenderAsync(name));
        }

        foreach (var name in new[] { "plain-crlf.md", "bom.md", "no-final-newline.md", "cyrillic.md" })
        {
            var (id, text) = (await h.FactsAsync(name)).First(f => !f.Text.Contains('\n', StringComparison.Ordinal));
            await h.UpdateAsync(id, text + " (changed)");
            var expected = Encoding.UTF8.GetString(before[name])
                .Replace(text, text + " (changed)", StringComparison.Ordinal);
            Assert.Equal(Encoding.UTF8.GetBytes(expected), File.ReadAllBytes(h.PathOf(name)));
            Assert.True((await h.ChangedAsync(name)).OwnWrite);
        }

        Assert.Empty(h.StrayFiles());
    }
}
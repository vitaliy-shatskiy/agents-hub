using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace AgentsHub.Memory.Tests;

/// <summary>The back-flow over every card fixture, split into nested classes (each its own collection) that run in parallel, each on its own copy of the imported <see cref="FixtureWorld" />; the big card runs alone.</summary>
public abstract class BackFlowFixtureWideTests(FixtureWorld world)
{
    private const int Parts = 3;
    private static readonly CancellationToken None = CancellationToken.None;

    private protected abstract IEnumerable<string> Names(IReadOnlyList<string> small);

    [Fact]
    public async Task EveryFixtureOfThePart_EditBackFlowRender_EqualsTheEditedFile()
    {
        var names = Names([.. FixtureWorld.Names(false).Where(n => n != FixtureWorld.Big)]).ToList();
        Assert.NotEmpty(names);
        await using var h = names.Contains(FixtureWorld.Big)
            ? await world.CloneAsync(false)
            : await world.CloneSmallAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        foreach (var name in names)
        {
            var bytes = File.ReadAllBytes(h.PathOf(name));
            var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF;
            var text = Encoding.UTF8.GetString(hasBom ? bytes[3..] : bytes);
            var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var edited = text.EndsWith(eol, StringComparison.Ordinal)
                ? text + eol + "One more line — added by hand, café naïve." + eol
                : text + eol + eol + "One more line — café.";
            File.WriteAllBytes(h.PathOf(name),
                [.. hasBom ? new byte[] { 0xEF, 0xBB, 0xBF } : [], .. Encoding.UTF8.GetBytes(edited)]);
            await h.ChangedAsync(name);
            Assert.Equal((hasBom ? "﻿" : "") + edited, await h.RenderAsync(name));
            Assert.True((await h.ChangedAsync(name)).OwnWrite, name);
        }
    }

    private static IEnumerable<string> Part(IReadOnlyList<string> small, int part)
    {
        return small.Where((_, i) => i % Parts == part);
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class BigCard(FixtureWorld world) : BackFlowFixtureWideTests(world)
    {
        private protected override IEnumerable<string> Names(IReadOnlyList<string> small)
        {
            return [FixtureWorld.Big];
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class Part0(FixtureWorld world) : BackFlowFixtureWideTests(world)
    {
        private protected override IEnumerable<string> Names(IReadOnlyList<string> small)
        {
            return Part(small, 0);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class Part1(FixtureWorld world) : BackFlowFixtureWideTests(world)
    {
        private protected override IEnumerable<string> Names(IReadOnlyList<string> small)
        {
            return Part(small, 1);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    public sealed class Part2(FixtureWorld world) : BackFlowFixtureWideTests(world)
    {
        private protected override IEnumerable<string> Names(IReadOnlyList<string> small)
        {
            return Part(small, 2);
        }
    }
}
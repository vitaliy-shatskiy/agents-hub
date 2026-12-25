using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Unindexed : ImportTests
    {
        [Fact]
        public async Task Unindexed_EachRealCardOnce_IndexedByAnyDirectoryThatShowsIt()
        {
            await StartAsync();
            var org = Directory.CreateDirectory(Path.Combine(_tree, "org", "memory")).FullName;
            Directory.CreateDirectory(Path.Combine(org, "sub"));
            File.WriteAllText(Path.Combine(org, "alpha.md"), CardText("alpha", "Alpha is listed by the work index."));
            File.WriteAllText(Path.Combine(org, "beta.md"), CardText("beta", "Beta is listed by the personal index."));
            File.WriteAllText(Path.Combine(org, "gamma.md"), CardText("gamma", "Gamma is listed by no index."));
            File.WriteAllText(Path.Combine(org, "sub", "delta.md"),
                CardText("delta", "Delta is listed by its folder's index."));
            File.WriteAllText(Path.Combine(org, "sub", "INDEX.md"), "- [Delta](delta.md) — the folder's card\n");
            TestLinks.Junction(Path.Combine(Work, "org"), org);
            TestLinks.Junction(Path.Combine(Personal, "org"), org);
            File.WriteAllText(Path.Combine(Work, "MEMORY.md"), "- [Alpha](org/alpha.md) — a\n");
            File.AppendAllText(Path.Combine(Personal, "MEMORY.md"), "- [Beta](org/beta.md) — b\n");
            IReadOnlyList<MemoryRoot> roots =
                [new(Personal, "Personal", "AA"), new(Work, "Acme", "WW"), new(org, "Acme", null)];

            var r = await Importer().ImportAsync(Only(roots), ChangeContext.Owner, None);

            var real = r.Unindexed.Select(u => RealPaths.Resolve(Path.Join(u.Directory, u.File))).ToList();
            Assert.Equal(real.Count, real.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var ofOrg = r.Unindexed.Where(u =>
                RealPaths.Resolve(Path.Join(u.Directory, u.File))
                    .StartsWith(RealPaths.Resolve(org), StringComparison.OrdinalIgnoreCase));
            Assert.Equal([(org, "gamma.md")], ofOrg.Select(u => (u.Directory, u.File)));
            Assert.Contains(r.Unindexed, u => u.Directory == Work && u.File == "vpn.md");
            Assert.Equal(12, r.Cards); // the fixture's eight, alpha, beta, gamma and delta: never an index
        }
    }
}
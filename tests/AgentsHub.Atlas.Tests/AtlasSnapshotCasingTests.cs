using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasSnapshotCasingTests
{
    [Fact]
    public void Build_TwoFilesAcrossACaseRename_OneCasingLookup()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows keys take the disk's casing");
        var tmp = Directory.CreateTempSubdirectory("atlas-casing-").FullName;
        try
        {
            var marker = Path.Combine(tmp, "Marker.txt");
            File.WriteAllText(marker, "x");
            File.WriteAllText(Path.Combine(tmp, "a.probe"), "a");
            File.WriteAllText(Path.Combine(tmp, "b.probe"), "b");
            var probe = new CasingProbe(marker);
            var sources =
                new AtlasSources(
                    new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), 1, [new IndexRoot(tmp, 1)]),
                    [probe]);

            _ = AtlasSnapshot.Build(sources, TestContext.Current.CancellationToken);

            Assert.Equal(2, probe.Seen.Count);
            Assert.EndsWith("/Marker.txt", probe.Seen[0], StringComparison.Ordinal);
            Assert.Equal(probe.Seen[0],
                probe.Seen[1]);
        }
        finally
        {
            TempDirs.DeleteTree(tmp);
        }
    }

    private sealed class CasingProbe(string marker) : IGraphParser
    {
        public List<string?> Seen { get; } = [];

        public string Name => "casing-probe";

        public bool Accepts(string path)
        {
            return path.EndsWith(".probe", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            Seen.Add(PathKeys.Canonical(marker.ToUpperInvariant()));
            var dir = Path.GetDirectoryName(marker)!;
            var onDisk = Directory.EnumerateFiles(dir, "marker.txt").Single();
            var flipped = Path.GetFileName(onDisk) == "Marker.txt" ? "marker.txt" : "Marker.txt";
            File.Move(onDisk, Path.Combine(dir, flipped));
            return new ParseResult([], [], []);
        }
    }
}
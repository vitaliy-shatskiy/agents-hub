using AgentsHub.Core;
using AgentsHub.Memory.Import;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The import report as the hub sends it over gRPC: the timeout lists reach the wire as the report holds them.</summary>
public sealed class MemoryImportWireTests
{
    [Fact]
    public void ToWire_ParseAndWorkTermTimeouts_BothReachTheReply()
    {
        var report = new MemoryImportReport(false, 1, 0, 2, 0, 0, 3, 0, [], [], [], [], [], [], [], [],
            new Dictionary<string, int>(), [], [])
        {
            WorkTermTimeouts = ["/mem/work.md"], ParseTimeouts = ["/mem/slow.md", "/mem/slower.md"]
        };

        var wire = MemoryGrpcService.ToWire(report);

        Assert.Equal(["/mem/work.md"], wire.WorkTermTimeouts);
        Assert.Equal(["/mem/slow.md", "/mem/slower.md"], wire.ParseTimeouts);
    }
}
using System.Text.Json;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasViewCountsTests
{
    /// <summary>A reference drawn from a column name alone is no foreign key: only the key columns are counted.</summary>
    [Fact]
    public void DataModel_ForeignKeys_AreTheColumnsOfTheReferencesThatAreKeysOfTheModel()
    {
        static NodeRef Table(string name)
        {
            return new NodeRef(NodeKinds.Table, "R@" + name);
        }

        static EdgeDraft Reference(string from, string to, string attrs)
        {
            return new EdgeDraft(Table(from), EdgeKinds.References, Table(to), Attrs: attrs);
        }

        var slot = new AtlasSlot(1, "parser:ef-model", "R/Data/Snapshot.cs",
        [
            Reference("ord_Line", "ord_Order",
                """{"refs":[{"column":"OrderId","soft":false},{"column":"ParentOrderId","soft":false}]}"""),
            Reference("ord_Line", "ubt_Org", """{"refs":[{"column":"OrgId","soft":true}]}""")
        ], []);

        using var doc = JsonDocument.Parse(AtlasViewCounts.Json(new AtlasSnapshot([], [slot], 1, [], [], [])));
        var model = doc.RootElement.GetProperty("views").GetProperty("data-model");

        Assert.Equal((2, 2, 1),
            (model.GetProperty("references").GetInt32(), model.GetProperty("foreignKeys").GetInt32(),
                model.GetProperty("softReferences").GetInt32()));
    }
}
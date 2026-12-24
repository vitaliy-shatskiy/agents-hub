namespace AgentsHub.Graph.Tests;

/// <summary>Relation forms are read only as relations, never from an annotation's prose.</summary>
public sealed partial class DecisionStateTests
{
    [Fact]
    public void Decision_RelationInsideAnAnnotation_IsNoRelation()
    {
        // "replaces Q1" inside Q2's own amended annotation is the annotation's prose, not Q2 replacing Q1
        var a = AttrsOf(Spec("## Decisions\n\n1. The first decision of the spec.\n"
                             + "2. The second decision of the spec. *(Amended by Q3: the store that replaces Q1 is kept.)*\n3. The third decision of the spec.\n"));
        Assert.Contains("\"state\":\"in-code\"", a["Q1"], StringComparison.Ordinal);
        Assert.Contains("\"state\":\"amended\"", a["Q2"], StringComparison.Ordinal);
    }

    [Fact]
    public void Decision_SupersedesARange_MarksEveryId()
    {
        var a = AttrsOf(Spec("## Decisions\n\n1. The first decision of the spec.\n2. The second decision of the spec.\n"
                             + "3. The third decision of the spec.\n4. The fourth one (supersedes Q1-Q3).\n5. The fifth one, amends Q4 - 4.\n"));
        foreach (var n in new[] { "Q1", "Q2", "Q3" })
            Assert.Contains("\"state\":\"superseded\",\"successor\":\"Q4\"", a[n], StringComparison.Ordinal);
        Assert.Contains("\"amendedBy\":\"Q5\"", a["Q4"], StringComparison.Ordinal);
    }
}

using AgentsHub.Memory.Push;

namespace AgentsHub.Memory.Tests;

public sealed class PackTableTests
{
    private const string Head = "facts[2]{id,class,text,why}:\n";

    private static List<PackRow> Rows(int count, int text, int why)
    {
        return
        [
            .. Enumerable.Range(1, count)
                .Select(i => new PackRow($"F-{i}", "personal", new string('v', text), new string('w', why), false))
        ];
    }

    /// <summary>Every budget short of the whole pack, so some end just past the table and short of its note.</summary>
    [Fact]
    public void Of_EveryBudgetShortOfTheWhole_NeverLonger_TheNoteSaysHowToReadTheRest()
    {
        var rows = Rows(5, 40, 20);
        var whole = PackTable.Of(rows, int.MaxValue);
        Assert.Equal((5, false), (whole.Kept.Count, whole.Truncated));

        for (var budget = 0; budget < whole.Text.Length; budget++)
        {
            var pack = PackTable.Of(rows, budget);
            Assert.InRange(pack.Text.Length, 0, budget);
            Assert.True(pack.Truncated);
            Assert.Equal(pack.Kept.Count > 0, pack.Text.EndsWith(" - aghub fact show <id>\n", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Of_BudgetOfTheWhole_NothingCut()
    {
        var whole = PackTable.Of(Rows(2, 3, 2), int.MaxValue);

        Assert.Equal(Head + "  F-1,personal,vvv,ww\n  F-2,personal,vvv,ww\n", whole.Text);
        Assert.Equal(whole.Text, PackTable.Of(Rows(2, 3, 2), whole.Text.Length).Text);
    }

    [Fact]
    public void Of_RowTooLong_LosesItsWhyFirst_ThenItsPlace()
    {
        var rows = Rows(2, 3, 200);

        // the why of the second goes: the table with both, and the note
        var cut = PackTable.Of([rows[0] with { Why = null }, rows[1]], 120);
        Assert.Equal(Head + "  F-1,personal,vvv,null\n  F-2,personal,vvv,null\ncut: F-2 - aghub fact show <id>\n",
            cut.Text);
        Assert.Equal(["F-2"], cut.Cut);

        // the second does not fit at all, a shorter third does
        var left = PackTable.Of([rows[0] with { Why = null }, rows[1] with { Text = new string('v', 200) },
            new PackRow("F-3", "work", "x", null, false)], 120);
        Assert.Equal([0, 2], left.Kept);
        Assert.EndsWith("more: F-2 - aghub fact show <id>\n", left.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Of_NoteDoesNotFit_TheLastRowGoesAndIsNamed()
    {
        var rows = Rows(2, 40, 2);
        rows[1] = rows[1] with { Cut = true }; // a shortened text needs the note
        var table = PackTable.Of(Rows(2, 40, 2), int.MaxValue).Text.Length;

        var pack = PackTable.Of(rows, table + 1);

        Assert.Equal([0], pack.Kept);
        Assert.Empty(pack.Cut);
        Assert.EndsWith("more: F-2 - aghub fact show <id>\n", pack.Text, StringComparison.Ordinal);
    }
}

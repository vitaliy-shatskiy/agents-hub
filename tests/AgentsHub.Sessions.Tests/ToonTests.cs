using System.Globalization;

namespace AgentsHub.Sessions.Tests;

public class ToonTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("line\nbreak", "\"line\\nbreak\"")]
    [InlineData("", "\"\"")]
    [InlineData("true", "\"true\"")]
    [InlineData("42", "\"42\"")]
    [InlineData("- item", "\"- item\"")]
    [InlineData("key: v", "\"key: v\"")]
    [InlineData("Тест", "Тест")]
    public void Scalar_QuotesExactlyWhenNeeded(string input, string expected)
    {
        Assert.Equal(expected, Toon.Scalar(input));
    }

    [Fact]
    public void Table_HasLengthHeaderAndIndentedRows()
    {
        Assert.Equal("ready[2]{id,p}:\n  DM-1,P1\n  DM-2,P2\n",
            Toon.Table("ready", ["id", "p"], [["DM-1", "P1"], ["DM-2", "P2"]]));
    }

    [Theory]
    [InlineData(" lead", "\" lead\"")]
    [InlineData("tab\t", "\"tab\\t\"")]
    [InlineData("-", "\"-\"")]
    [InlineData("#tag", "\"#tag\"")]
    [InlineData("a#b", "a#b")]
    [InlineData("1.5e-3", "\"1.5e-3\"")]
    [InlineData("05", "\"05\"")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("x[1]", "\"x[1]\"")]
    [InlineData("{}", "\"{}\"")]
    [InlineData("back\\slash", "\"back\\\\slash\"")]
    [InlineData("bell\u0007", "\"bell\\u0007\"")]
    [InlineData("cr\r", "\"cr\\r\"")]
    [InlineData("True", "True")]
    [InlineData("a-b", "a-b")]
    public void Scalar_FollowsSpecQuotingRules(string input, string expected)
    {
        Assert.Equal(expected, Toon.Scalar(input));
    }

    [Fact]
    public void Scalar_NonStrings()
    {
        Assert.Equal("null", Toon.Scalar(null));
        Assert.Equal("true", Toon.Scalar(true));
        Assert.Equal("-12", Toon.Scalar(-12L));
        Assert.Equal("1.5", Toon.Scalar(1.5000m));
        Assert.Equal("3", Toon.Scalar(3.0m));
        Assert.Equal("1000000", Toon.Scalar(1e6));
        Assert.Equal("0.000001", Toon.Scalar(1e-6));
        Assert.Equal("0", Toon.Scalar(-0.0));
        Assert.Equal("null", Toon.Scalar(double.NaN));
        // the minute form holds a colon, which spec 7.2 requires to be quoted
        Assert.Equal("\"2026-10-06T05:00Z\"", Toon.Scalar(DateTimeOffset.Parse("2026-10-06T08:00:59+03:00", CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("+1", "\"+1\"")]
    [InlineData("-0.5", "\"-0.5\"")]
    [InlineData("1E5", "\"1E5\"")]
    [InlineData("1e+5", "\"1e+5\"")]
    [InlineData("1.", "1.")]
    [InlineData(".5", ".5")]
    [InlineData("1e", "1e")]
    [InlineData("1e+", "1e+")]
    [InlineData("+", "+")]
    [InlineData("1.5E-3x", "1.5E-3x")]
    [InlineData("1.e5", "1.e5")]
    [InlineData("١٢", "١٢")]
    public void Scalar_NumberLikeTextIsQuoted(string input, string expected)
    {
        Assert.Equal(expected, Toon.Scalar(input));
    }

    [Theory]
    [InlineData("a.b_9", "a.b_9: 1")]
    [InlineData("_x", "_x: 1")]
    [InlineData("1a", "\"1a\": 1")]
    [InlineData("", "\"\": 1")]
    [InlineData("a-b", "\"a-b\": 1")]
    [InlineData(".a", "\".a\": 1")]
    [InlineData("clé", "\"clé\": 1")]
    [InlineData("é", "\"é\": 1")]
    public void Line_KeyStaysBareOnlyWhenSpecAllows(string key, string expected)
    {
        Assert.Equal(expected, Toon.Line(key, 1));
    }

    [Fact]
    public void Fields_AndLine()
    {
        Assert.Equal("capsule:\n  project: DM\n  since: null\n",
            Toon.Fields("capsule", [("project", "DM"), ("since", null)]));
        Assert.Equal("more: 3 not shown", Toon.Line("more", "3 not shown"));
    }

    [Fact]
    public void QuotedCells_RoundTripThroughTheTestParser()
    {
        var hostile = "a,b \"q\" line\nbreak: x\\y";
        var row = Toon.Table("t", ["a", "b"], [[hostile, "z"]]).Split('\n')[1].Trim();
        Assert.Equal([hostile, "z"], ToonTestParser.SplitRow(row).Select(ToonTestParser.Unquote), StringComparer.Ordinal);
    }
}

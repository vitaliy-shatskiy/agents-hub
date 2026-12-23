namespace AgentsHub.Sessions.Tests;

public class CapsuleStandingTests
{
    private const string Show = " - aghub fact show <id>";

    // the text of a capsule before the standing block existed, byte for byte
    private const string Before = """
                                  capsule:
                                    project: DM
                                    since: null
                                    generated: "2026-10-06T08:00Z"
                                  changed[1]{id,what,by}:
                                    DM-1,status open->done,"s:1a2b3c4d"
                                  mine[1]{id,status,by,title}:
                                    DM-2,in_progress,"s:1a2b3c4d",Spec
                                  ready[2]{id,p,size,title}:
                                    DM-10,P1,S,Fix it
                                    DM-11,P1,S,Fix it
                                  pointers: "aghub show <id> | aghub find \"<q>\" | aghub ready"
                                  verbs: add · note · close · claim · release · show · find

                                  """;

    private static CapsuleData Data(int ready = 2, string title = "Fix it")
    {
        return new CapsuleData(
            "DM", null, DateTimeOffset.Parse("2026-10-06T08:00Z"),
            [new ChangedLine("DM-1", "status open->done", "s:1a2b3c4d")],
            [new MineLine("DM-2", "in_progress", "s:1a2b3c4d", "Spec")],
            Enumerable.Range(10, ready).Select(i => new ReadyLine($"DM-{i}", "P1", "S", title)).ToList(),
            [], [], 7, null);
    }

    private static List<StandingLine> Facts(int count, int length = 40)
    {
        return
        [
            .. Enumerable.Range(1, count).Select(i =>
                new StandingLine($"F-{i}", $"Rule {i} " + new string('r', length - $"Rule {i} ".Length)))
        ];
    }

    private static string Block(string text)
    {
        var from = text.IndexOf("standing", StringComparison.Ordinal);
        var to = text.IndexOf("changed[", StringComparison.Ordinal);
        return from < 0 ? "" : text[from..to];
    }

    [Fact]
    public void NoStandingFact_TheCapsuleIsByteForByteWhatItWas()
    {
        var r = CapsuleBuilder.Build(Data());

        Assert.Equal(Before.ReplaceLineEndings("\n"), r.Text);
        Assert.False(r.Truncated);
    }

    [Fact]
    public void StandingFacts_ComeFirstAfterTheHeader_AndTheRestIsUnchanged()
    {
        var before = Before.ReplaceLineEndings("\n");
        var header = before[..before.IndexOf("changed[", StringComparison.Ordinal)];

        var r = CapsuleBuilder.Build(Data() with
        {
            Standing =
            [
                new StandingLine("F-3", "Answer in short sentences."),
                new StandingLine("F-8", "Ask before a deploy, always.")
            ]
        });

        Assert.Equal(
            header +
            "standing[2]{id,text}:\n  F-3,Answer in short sentences.\n  F-8,\"Ask before a deploy, always.\"\n" +
            before[header.Length..], r.Text);
        Assert.False(r.Truncated);
    }

    [Fact]
    public void StaleFact_StartsWithCheck_AndLinesAreJoined()
    {
        var (text, truncated) = CapsuleBuilder.Standing([new StandingLine("F-3", "First line\n  second line\n", true)],
            0, CapsuleBuilder.StandingBudget);

        Assert.Equal(("standing[1]{id,text}:\n  F-3,\"check: First line / second line\"\n", false), (text, truncated));
    }

    [Fact]
    public void TwelveLongFacts_TheBlockKeepsToItsBudget_NamesEveryFactLeftOut_AndTheRestStillShows()
    {
        var facts = Facts(12, 150);

        var r = CapsuleBuilder.Build(Data() with { Standing = facts });

        var block = Block(r.Text);
        Assert.InRange(block.Length, 1, CapsuleBuilder.StandingBudget);
        Assert.True(r.Truncated);
        Assert.InRange(r.Text.Length, 1, CapsuleBuilder.Budget);
        var lines = block.TrimEnd('\n').Split('\n');
        var shown = lines.Skip(1).Where(l => l.StartsWith("  ", StringComparison.Ordinal))
            .Select(l => l.Trim().Split(',')[0]).ToList();
        Assert.Equal(["F-1", "F-2", "F-3", "F-4", "F-5"], shown);
        Assert.Equal("more: F-6 F-7 F-8 F-9 F-10 F-11 F-12 not shown" + Show, lines[^1]);
        Assert.Contains("ready[2]", r.Text);
    }

    [Fact]
    public void LongText_IsCutAtTheCell_AndNamedAsCut()
    {
        var (text, truncated) =
            CapsuleBuilder.Standing(
                [new StandingLine("F-1", new string('a', 300)), new StandingLine("F-2", "Short one.")], 0,
                CapsuleBuilder.StandingBudget);

        Assert.True(truncated);
        Assert.Equal(
            $"standing[2]{{id,text}}:\n  F-1,{new string('a', CapsuleBuilder.StandingCell - 1)}…\n  F-2,Short one.\nmore: F-1 cut{Show}\n",
            text);
    }

    [Fact]
    public void RowThatDoesNotFit_IsLeftOut_AndALaterShorterOneStillFits()
    {
        List<StandingLine> facts = [new("F-1", "Short."), new("F-2", new string('b', 190)), new("F-3", "Brief.")];

        var (text, truncated) = CapsuleBuilder.Standing(facts, 0, 120);

        Assert.True(truncated);
        Assert.Equal($"standing[2]{{id,text}}:\n  F-1,Short.\n  F-3,Brief.\nmore: F-2 not shown{Show}\n", text);
        Assert.InRange(text.Length, 1, 120);
    }

    [Fact]
    public void MoreFactsThanTheNoteNames_AreCounted_AndTheListCommandIsGiven()
    {
        var (text, truncated) = CapsuleBuilder.Standing(Facts(20, 150), 4, CapsuleBuilder.StandingBudget);

        Assert.True(truncated);
        Assert.InRange(text.Length, 1, CapsuleBuilder.StandingBudget);
        // 4 shown; 16 left out, 10 of them named, 6 and the 4 unread counted
        Assert.EndsWith(
            "more: F-5 F-6 F-7 F-8 F-9 F-10 F-11 F-12 F-13 F-14 +10 not shown" + Show +
            " | aghub fact list --kind standing\n", text);
        Assert.StartsWith("standing[4]{id,text}:\n", text);
    }

    [Fact]
    public void FewFacts_AllShown_ButUnreadOnesAreSaid()
    {
        var (text, truncated) =
            CapsuleBuilder.Standing([new StandingLine("F-1", "Short.")], 2, CapsuleBuilder.StandingBudget);

        Assert.Equal(
            ($"standing[1]{{id,text}}:\n  F-1,Short.\nmore: +2 not shown{Show} | aghub fact list --kind standing\n",
                true), (text, truncated));
    }

    [Theory]
    [InlineData(60, "standing: F-1 F-2 not shown - aghub fact show <id>\n")]
    [InlineData(20, "")]
    [InlineData(0, "")]
    public void NoRoomForARow_TheIdsAlone_OrNothing(int budget, string expected)
    {
        var (text, truncated) =
            CapsuleBuilder.Standing(
            [
                new StandingLine("F-1", "A fact of some length."),
                new StandingLine("F-2", "Another fact of some length.")
            ], 0, budget);

        Assert.Equal((expected, true), (text, truncated));
    }

    [Fact]
    public void WhatTheBlockLeavesOfItsBudget_GoesToTheOtherSections()
    {
        var busy = Data(5, new string('x', 300));

        var alone = CapsuleBuilder.Build(busy);
        var with = CapsuleBuilder.Build(busy with { Standing = [new StandingLine("F-1", "Short.")] });

        Assert.False(alone.Truncated);
        Assert.False(with.Truncated);
        Assert.Equal(alone.Text.Length + "standing[1]{id,text}:\n  F-1,Short.\n".Length, with.Text.Length);
    }

    [Fact]
    public void FullBlock_TheOtherSectionsAreTrimmedToWhatIsLeft_NeverTheBlock()
    {
        var busy = Data(5, new string('x', 330));

        var r = CapsuleBuilder.Build(busy with { Standing = Facts(12, 150) });

        Assert.True(r.Truncated);
        Assert.InRange(r.Text.Length, 1, CapsuleBuilder.Budget);
        Assert.Contains("standing[5]{id,text}:", r.Text);
        Assert.Contains("changed[1]", r.Text);
    }

    [Fact]
    public void TinyBudget_TheBlockNeverPushesTheCapsulePastIt()
    {
        var d = Data(0) with { Standing = Facts(12, 150) };
        var bare = CapsuleBuilder.Build(Data(0) with { Changed = [], Mine = [] }, 0).Text;

        var r = CapsuleBuilder.Build(d, bare.Length + 100);

        Assert.InRange(r.Text.Length, bare.Length, bare.Length + 100);
    }
}
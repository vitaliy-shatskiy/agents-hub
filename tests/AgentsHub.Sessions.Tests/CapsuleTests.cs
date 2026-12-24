namespace AgentsHub.Sessions.Tests;

public class CapsuleTests
{
    private static CapsuleData Data(int ready, string title = "Fix it")
    {
        return new CapsuleData(
            "DM", null, DateTimeOffset.Parse("2026-10-06T08:00Z"),
            [new ChangedLine("DM-1", "status open->done", "s:1a2b3c4d")],
            [new MineLine("DM-2", "in_progress", "s:1a2b3c4d", "Spec")],
            Enumerable.Range(10, ready).Select(i => new ReadyLine($"DM-{i}", "P1", "S", title)).ToList(),
            [], [], 7, null);
    }

    [Fact]
    public void SectionsComeInDecidedOrder()
    {
        var text = CapsuleBuilder.Build(Data(2)).Text;
        var order = new[] { "capsule:", "changed[", "mine[", "ready[", "pointers:" }
            .Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.All(order, i => Assert.True(i >= 0));
        Assert.Equal(order.Order(), order);
    }

    [Fact]
    public void OverBudget_DropsFromTheBottomAndSaysSo()
    {
        var r = CapsuleBuilder.Build(Data(5, new string('x', 450)), 2000);
        Assert.True(r.Text.Length <= 2000);
        Assert.True(r.Truncated);
        Assert.Contains("changed[1]", r.Text);
        Assert.DoesNotContain("pointers:", r.Text);
        Assert.Matches(@"ready\[\d\]\{id,p,size,title\}:", r.Text);
        Assert.Contains("more: ", r.Text);
    }

    [Fact]
    public void DefaultBudget_IsTheThreeThousandCharacterCap_AndHoldsAnOversizedCapsule()
    {
        var big = Data(5, new string('x', 450)) with
        {
            Mine =
            [
                .. Enumerable.Range(1, 45).Select(i =>
                    new MineLine($"DM-{100 + i}", "in_progress", "s:1a2b3c4d", new string('m', 80)))
            ]
        };

        var r = CapsuleBuilder.Build(big);

        Assert.Equal(3000, CapsuleLimits.Cap);
        Assert.Equal(CapsuleLimits.Cap, CapsuleBuilder.Budget);
        Assert.True(r.Truncated);
        Assert.InRange(r.Text.Length, 1, 3000);
    }

    private static IEnumerable<string> SectionRows(string text, string section)
    {
        return text.Split('\n').SkipWhile(l => !l.StartsWith(section + "[", StringComparison.Ordinal)).Skip(1)
            .TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal));
    }

    [Fact]
    public void HostileTitles_StayValidToonWithinBudget()
    {
        var r = CapsuleBuilder.Build(Data(5, "a,b \"q\" line\nbreak: Кирилиця, 日本"), 2000);
        Assert.True(r.Text.Length <= 2000);
        var rows = SectionRows(r.Text, "ready").ToList();
        Assert.Equal(5, rows.Count);
        Assert.All(rows,
            row => Assert.Equal(4, ToonTestParser.SplitRow(row.Trim()).Count));
        Assert.DoesNotContain("line\nbreak", r.Text);
    }

    [Fact]
    public void WithinBudget_NothingIsDropped()
    {
        var r = CapsuleBuilder.Build(Data(5));
        Assert.False(r.Truncated);
        Assert.Equal(5, SectionRows(r.Text, "ready").Count());
        Assert.DoesNotContain("more: ", r.Text);
        Assert.Equal(7, r.LastSeq);
        Assert.Equal("DM", r.ProjectKey);
    }

    [Fact]
    public void TrimmedSection_HeaderCountsShownRows_MoreLineCounted()
    {
        var full = CapsuleBuilder.Build(Data(5, new string('x', 100)), int.MaxValue).Text;
        var pointers = full.Split('\n').First(l => l.StartsWith("pointers:", StringComparison.Ordinal)).Length + 1;
        var row = SectionRows(full, "ready").First().Length + 1;
        var budget = full.Length - pointers - row;
        var r = CapsuleBuilder.Build(Data(5, new string('x', 100)), budget);
        Assert.True(r.Text.Length <= budget);
        Assert.Contains("ready[3]{id,p,size,title}:", r.Text);
        Assert.Equal(3, SectionRows(r.Text, "ready").Count());
        Assert.EndsWith("more: 2 not shown\nverbs: " + CapsuleBuilder.Verbs + "\n", r.Text);
    }

    [Fact]
    public void OlderChanges_SaySo_JoinedWithTheTrimCount()
    {
        var older = Data(0) with { OlderChanges = true };
        Assert.Contains("\n" + Toon.Line("more", "older changes not shown") + "\n", CapsuleBuilder.Build(older).Text);

        var many = older with
        {
            Changed = [.. Enumerable.Range(1, 30).Select(i => new ChangedLine($"DM-{i}", "note", "owner"))]
        };
        var r = CapsuleBuilder.Build(many, 300);
        Assert.True(r.Text.Length <= 300);
        Assert.Contains(
            "\n" + Toon.Line("more",
                $"{30 - SectionRows(r.Text, "changed").Count()} not shown, older changes not shown") + "\n", r.Text);
    }

    [Fact]
    public void EmptySections_AreLeftOut()
    {
        var text = CapsuleBuilder.Build(Data(0) with { Changed = [] }).Text;
        Assert.DoesNotContain("changed[", text);
        Assert.DoesNotContain("ready[", text);
        Assert.DoesNotContain("worktrees[", text);
        Assert.DoesNotContain("ids[", text);
        Assert.Contains("mine[1]{id,status,by,title}:\n  DM-2,in_progress,\"s:1a2b3c4d\",Spec\n", text);
    }

    [Fact]
    public void Projectless_HasHeaderMinePointersAndHint()
    {
        var d = Data(3) with { ProjectKey = null, Hint = "aghub project add --key <KEY> --name <name> --path /work/x" };
        var text = CapsuleBuilder.Build(d).Text;
        Assert.StartsWith("capsule:\n  project: \"-\"\n", text);
        Assert.DoesNotContain("changed[", text);
        Assert.DoesNotContain("ready[", text);
        Assert.Contains("mine[1]", text);
        Assert.Contains("pointers: ", text);
        Assert.EndsWith("hint: aghub project add --key <KEY> --name <name> --path /work/x\n", text);
    }

    [Fact]
    public void WorktreesAndIds_FollowReady()
    {
        var d = Data(1) with
        {
            Worktrees = [new WorktreeLine(@"D:\trees\fix-1", "fix/1-thing", "DM-1")],
            Unacked = [new IdLine("DM-?a1b2c3", "DM-11")]
        };
        var text = CapsuleBuilder.Build(d).Text;
        var order = new[]
            {
                "ready[", "worktrees[1]{path,branch,task}:", "ids[1]{placeholder,id}:\n  DM-?a1b2c3,DM-11\n",
                "pointers:"
            }
            .Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.All(order, i => Assert.True(i >= 0));
        Assert.Equal(order.Order(), order);
    }
}
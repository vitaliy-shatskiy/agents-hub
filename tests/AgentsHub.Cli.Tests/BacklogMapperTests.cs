using AgentsHub.Cli.Import;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Import;

namespace AgentsHub.Cli.Tests;

public class BacklogMapperTests
{
    private static string Fixture(string name)
    {
        return Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    }

    private static IReadOnlyList<ImportRow> Rows()
    {
        return BacklogMapper.Map(BacklogJsonlReader.Read(Fixture("backlog-sample.jsonl")), [], "DM");
    }

    [Fact]
    public void DuplicateAndMissingIds_AllImported()
    {
        var src = BacklogJsonlReader.Read(Fixture("backlog-sample.jsonl"));
        var rows = Rows();
        Assert.Equal(src.Count, rows.Count);
        Assert.Equal(rows.Count, rows.Select(r => r.Number).Distinct().Count());
        Assert.Contains(rows, r => r.ExternalId == "7" && r.Number == 7);
        Assert.Contains(rows,
            r => r.ExternalId.StartsWith("7~", StringComparison.Ordinal) && r.Number > src.Max(s => s.Id ?? 0));
        Assert.Equal(2, rows.Count(r => r.ExternalId.StartsWith('L')));
    }

    [Fact]
    public void Decision_BecomesWaitingDecisionNeedsOwner()
    {
        Assert.All(Rows().Where(r => r.Type == "Decision" && r.Status != ItemStatus.Dropped), r =>
        {
            Assert.Equal(ItemStatus.Waiting, r.Status);
            Assert.Contains("needs-owner", r.Labels);
        });
    }

    [Fact]
    public void NonDoneTwinOfADoneRow_IsDroppedAndLinked_NotLive()
    {
        var rows = Rows().Where(r => r.ExternalId == "5" || r.ExternalId.StartsWith("5~", StringComparison.Ordinal))
            .ToList();
        var done = rows.Single(r => r.Status == ItemStatus.Done);
        var twin = rows.Single(r => r.Status != ItemStatus.Done);
        Assert.Equal(5, done.Number);
        Assert.Equal(ItemStatus.Dropped, twin.Status);
        Assert.DoesNotContain("needs-owner", twin.Labels);
        Assert.Contains(("duplicates", done.Number), twin.Links);
    }

    [Fact]
    public void TwoDoneTwins_TheUnnumberedOneIsRelated()
    {
        var twin = Rows().Single(r => r.ExternalId.StartsWith("7~", StringComparison.Ordinal));
        Assert.Equal((ItemStatus.Done, "7~9"), (twin.Status, twin.ExternalId));
        Assert.Equal([("related", 7)], twin.Links);
    }

    [Fact]
    public void Fields_MapAsSpecified()
    {
        var rows = Rows().ToDictionary(r => r.ExternalId);
        var open = rows["1"];
        Assert.Equal(("backlog", "Task", ItemStatus.Open, "Open item one.", TaskSize.S),
            (open.ExternalSystem, open.Type, open.Status, open.Title, open.Size));
        Assert.Equal("**Open item one.** Rotate the sample logs weekly.", open.Description);
        Assert.Equal(["context: from a review"], open.Notes);
        var done = rows["6"];
        Assert.Equal(("Lead row.", ItemStatus.Done, "imported from backlog"),
            (done.Title, done.Status, done.ClosedReason));
        Assert.Equal(new DateTimeOffset(2026, 8, 4, 0, 0, 0, TimeSpan.Zero), done.ClosedAt);
        Assert.Equal("**#6 Lead row.** Closed after two leads.", done.Description);
        Assert.Equal(["where: src/c.cs", "lead: first lead; second lead"], done.Notes);
        Assert.Equal(["context: old", "struck: true"], rows["8"].Notes);
        Assert.Null(rows["10"].Size);
        Assert.Equal(["context: misc", "size: — (watch)"], rows["10"].Notes);
        Assert.Contains("Добрий день.", rows["10"].Description);
        Assert.True(rows["9"].Description!.Length > 9_000);
        Assert.Equal("Row without id, with commas, \"quotes\"", rows["L7"].Title);
    }

    [Fact]
    public void DroppedTwin_TakesTheDoneTwinsClosedAt()
    {
        var twin = Rows().Single(r => r.ExternalId == "5~4");
        Assert.Equal(new DateTimeOffset(2026, 8, 6, 0, 0, 0, TimeSpan.Zero), twin.ClosedAt);
        Assert.Equal("superseded: duplicate backlog row, see DM-5", twin.ClosedReason);
        Assert.Equal("Decision", twin.Type);
    }

    [Fact]
    public void Threads_ContinueAfterTheBacklogNumbers()
    {
        var threads = OpenThreadsReader.Read(Fixture("open-threads-sample.md"));
        var rows = BacklogMapper.Map(BacklogJsonlReader.Read(Fixture("backlog-sample.jsonl")), threads, "DM");
        var imported = rows.Where(r => r.ExternalSystem == "open-threads").ToList();
        var maxBacklog = rows.Where(r => r.ExternalSystem == "backlog").Max(r => r.Number);
        Assert.Equal(
            [("1", maxBacklog + 1, "First thread title."), ("2", maxBacklog + 2, "Second thread spanning two lines.")],
            imported.Select(r => (r.ExternalId, r.Number, r.Title)));
        Assert.All(imported, r => Assert.Equal(ItemStatus.Open, r.Status));
    }

    [Theory]
    [InlineData("**Bold lead.** rest of it", "Bold lead.")]
    [InlineData("**#656 Agents Hub design.** more", "Agents Hub design.")]
    [InlineData("First sentence. Second one.", "First sentence.")]
    [InlineData("", "(untitled L9)")]
    [InlineData("Fix the **important** thing. More text.", "Fix the important thing.")]
    [InlineData("Two tiers (asked «now») — **MEASURED: 12 ms", "Two tiers (asked «now») — MEASURED: 12 ms")]
    [InlineData("Run `aghub ready` after the import. Then rest.", "Run aghub ready after the import.")]
    [InlineData("**_Nested_ __markers__ and `code` *here*.** rest", "Nested markers and code here.")]
    [InlineData("**Привіт, _світе_.** Далі текст.", "Привіт, світе.")]
    [InlineData("Keep snake_case and 2 * 3 as they are. Rest.", "Keep snake_case and 2 * 3 as they are.")]
    [InlineData("Spaces   **inside**\tcollapse. Rest.", "Spaces inside collapse.")]
    [InlineData("Half**bold**word and a__b. Rest.", "Halfboldword and ab.")]
    [InlineData("****", "(untitled L9)")]
    [InlineData("**`__`**", "(untitled L9)")]
    [InlineData("*_* `` __", "(untitled L9)")]
    public void TitleOf_Rules(string text, string expected)
    {
        Assert.Equal(expected, BacklogMapper.TitleOf(text, 9));
    }

    [Fact]
    public void TitleOf_StripsMarkersFromTheTitleOnly_DescriptionKeepsTheText()
    {
        const string item = "Use `HubWriter` for **every** write. More.";
        var row = BacklogMapper.Map([new BacklogRow(1, 1, "open", item, null, null, null, null, null, null, null)], [], "DM")
            .Single();
        Assert.Equal(("Use HubWriter for every write.", item), (row.Title, row.Description));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("—")]
    [InlineData(" — ")]
    public void SizeWithoutAValue_WritesNoSizeNote(string size)
    {
        var row = BacklogMapper.Map([new BacklogRow(1, 1, "open", "x", null, size, null, null, null, null, null)], [], "DM")
            .Single();
        Assert.Equal((null, 0), (row.Size, row.Notes.Count));
    }

    [Fact]
    public void LongTitle_IsCutAtAWordBoundaryWithEllipsis()
    {
        var t = BacklogMapper.TitleOf(string.Join(' ', Enumerable.Repeat("word", 60)), 1);
        Assert.Equal(string.Join(' ', Enumerable.Repeat("word", 15)) + "…",
            t);
        Assert.True(t.Length <= 80);
    }

    [Theory]
    [InlineData("Call get_user_name and MAX_TITLE_LEN from a_b_c. Rest.",
        "Call get_user_name and MAX_TITLE_LEN from a_b_c.")]
    [InlineData("Area is 2 * 3 * w. Rest.", "Area is 2 * 3 * w.")]
    [InlineData("See https://example.com/a_b/_c_/__init__.py?x=_1_ for *details*. Rest.",
        "See https://example.com/a_b/_c_/__init__.py?x=_1_ for details.")]
    [InlineData("**Docs at https://example.com/a_b_** moved", "Docs at https://example.com/a_b_")]
    [InlineData("🚀🔥", "🚀🔥")]
    [InlineData("**🚀** launch day", "🚀")]
    [InlineData("—", "—")]
    public void TitleOf_KeepsWhatIsNotAMarker(string text, string expected)
    {
        Assert.Equal(expected, BacklogMapper.TitleOf(text, 9));
    }

    [Fact]
    public void Title_OfExactly80Characters_IsNotCut_81IsCut()
    {
        var eighty = string.Join(' ', Enumerable.Repeat("abcd", 16)) + "e";
        Assert.Equal(80, eighty.Length);
        Assert.Equal(eighty, BacklogMapper.TitleOf(eighty, 1));

        var cut = BacklogMapper.TitleOf(eighty + "f", 1);
        Assert.Equal(string.Join(' ', Enumerable.Repeat("abcd", 15)) + "…", cut);
    }

    [Fact]
    public void OneLongWord_IsCutHardAtTheLimit()
    {
        var url = "https://example.com/" + new string('a', 180);
        var t = BacklogMapper.TitleOf(url, 1);
        Assert.Equal(url[..79] + "…", t);
        Assert.Equal(80, t.Length);
    }

    [Fact]
    public void HardCut_NeverSplitsASurrogatePair()
    {
        var t = BacklogMapper.TitleOf(new string('a', 78) + "🚀🚀🚀", 1);
        Assert.Equal(new string('a', 78) + "…", t);
    }

    [Fact]
    public void LongTitle_MarkersDoNotCountTowardsTheCut()
    {
        var t = BacklogMapper.TitleOf(string.Join(' ', Enumerable.Repeat("`word`", 16)), 1);
        Assert.Equal(string.Join(' ', Enumerable.Repeat("word", 16)), t);
    }

    [Fact]
    public void UnknownStatus_FailsNamingTheLine()
    {
        Assert.Contains("line 1",
            Assert.Throws<InvalidDataException>(() =>
                    BacklogMapper.Map([new BacklogRow(1, 1, "maybe", "x", null, null, null, null, null, null, null)],
                        [], "DM"))
                .Message);
    }

    [Theory]
    [InlineData("""{"id":"7","status":"open"}""", "key 'id'")]
    [InlineData("""{"id":7,"status":"open","lead":"one"}""", "key 'lead'")]
    [InlineData("""{"id":7,"status":"open","struck":"true"}""", "key 'struck'")]
    [InlineData("""{"id":7,"status":"open","colour":"red"}""", "unknown key 'colour'")]
    [InlineData("""[1,2]""", "not a JSON object")]
    public void Reader_RejectsTheWholeFile_NamingLineAndKey(string badLine, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"backlog-{Guid.NewGuid():N}.jsonl");
        File.WriteAllText(path, $"{{\"id\":1,\"status\":\"open\",\"item\":\"ok\"}}\n{badLine}\n");
        try
        {
            var message = Assert.Throws<InvalidDataException>(() => BacklogJsonlReader.Read(path)).Message;
            Assert.Contains("line 2", message);
            Assert.Contains(expected, message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
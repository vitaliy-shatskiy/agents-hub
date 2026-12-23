namespace AgentsHub.Cli.Tests;

public class OutputTests
{
    private static long Ms(int hour, int minute)
    {
        return new DateTimeOffset(2026, 10, 6, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    }

    [Fact]
    public void Show_Golden()
    {
        var task = new TaskInfo
        {
            DisplayId = "DM-162", Type = "Task", Status = "in_progress", DisplayStatus = "blocked", IsBlocked = true,
            Priority = "P1", Size = "S",
            Title = "Pipe ACL, owner only", Revision = 3, ClaimedBy = "s1", ExternalSystem = "backlog",
            ExternalId = "162",
            Description = "line1\nline2", CreatedAt = Ms(4, 28), UpdatedAt = Ms(5, 0),
            Labels = { "by-agent", "needs-owner" }
        };
        var item = new ShowItem { Task = task, BlockedBy = { "DM-161 blocks (open)" } };
        item.Notes.Add(new NoteInfo { Text = "context: seen in review", CreatedAt = Ms(4, 28), By = "s1" });
        item.Notes.Add(new NoteInfo { Text = "no author", CreatedAt = Ms(4, 30) });
        item.Links.Add(new LinkInfo { Id = 17, From = "DM-161", Type = "blocks", To = "DM-162" });

        Assert.Equal("""
                     task:
                       id: DM-162
                       type: Task
                       status: in_progress
                       blocked: true
                       p: P1
                       size: S
                       title: "Pipe ACL, owner only"
                       rev: 3
                       labels: by-agent needs-owner
                       claimed_by: s1
                       external: "backlog:162"
                       created: "2026-10-06T04:28Z"
                       updated: "2026-10-06T05:00Z"
                       description: "line1\nline2"
                     notes[2]{at,by,text}:
                       "2026-10-06T04:28Z",s1,"context: seen in review"
                       "2026-10-06T04:30Z",null,no author
                     links[1]{id,from,type,to}:
                       17,DM-161,blocks,DM-162
                     blocked_by[1]{reason}:
                       DM-161 blocks (open)

                     """.ReplaceLineEndings("\n"), Output.Show(new ShowReply { Items = { item } }, true));
    }

    [Fact]
    public void History_ReadinessWithAndWithoutCause_Golden()
    {
        var reply = new HistoryReply { DisplayId = "DM-3" };
        reply.Entries.Add(new HistoryEntry
        { At = Ms(4, 28), Kind = "readiness", Op = "blocked", Agent = "s1", Cause = "DM-2" });
        reply.Entries.Add(new HistoryEntry { At = Ms(4, 30), Kind = "readiness", Op = "unblocked" });
        reply.Entries.Add(new HistoryEntry
        {
            At = Ms(5, 0), Kind = "task", Op = "update", Session = "x1",
            Changes = { new FieldChange { Field = "status", From = "open", To = "done" } }
        });

        Assert.Equal("""
                     history[3]{at,by,session,field,from,to,text}:
                       "2026-10-06T04:28Z",s1,null,null,null,null,blocked by DM-2
                       "2026-10-06T04:30Z",null,null,null,null,null,unblocked
                       "2026-10-06T05:00Z",null,x1,status,open,done,null

                     """.ReplaceLineEndings("\n"), Output.History(reply));
    }

    [Fact]
    public void Show_WithoutExplain_HasNoBlockedBy_AndBoundsTheNotes()
    {
        var item = new ShowItem { Task = FakeHub.Info("DM-1") };
        item.Notes.Add(Enumerable.Range(1, 53).Select(i => new NoteInfo { Text = $"n{i}", CreatedAt = Ms(4, 0) }));

        var text = Output.Show(new ShowReply { Items = { item } }, false);

        Assert.DoesNotContain("blocked_by", text);
        Assert.Contains("notes[50]{at,by,text}:", text);
        Assert.DoesNotContain(",n3\n", text);
        Assert.Contains(",n53\n", text);
        Assert.Contains("more: 3 earlier notes not shown - aghub show DM-1 --json\n", text);
    }

    [Fact]
    public async Task List_Truncated_StatesTheRemainderAndTheNextCommand()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["List"] = _ => new ListReply
                {
                    Tasks = { FakeHub.Info("DM-211", title: "a"), FakeHub.Info("DM-212", title: "b, c") },
                    Remaining = 37
                }
            }
        };

        var (exit, output, _) = await hub.RunAsync("list");

        Assert.Equal(0, exit);
        Assert.Equal("""
                     tasks[2]{id,status,p,size,title}:
                       DM-211,open,P2,null,a
                       DM-212,open,P2,null,"b, c"
                     more: 37 not shown - aghub list --status open --after 212 --after-id 0

                     """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public async Task List_NextCommand_KeepsTheGivenFilters()
    {
        var hub = new FakeHub
        { Replies = { ["List"] = _ => new ListReply { Tasks = { FakeHub.Info("AG-9") }, Remaining = 1 } } };
        var (_, output, _) = await hub.RunAsync("list", "--status", "decision", "--grep", "pipe acl", "--limit", "1");
        Assert.EndsWith(
            "more: 1 not shown - aghub list --status decision --grep \"pipe acl\" --limit 1 --after 9 --after-id 0\n",
            output);
    }

    [Fact]
    public async Task List_Complete_HasNoMoreLine()
    {
        var hub = new FakeHub { Replies = { ["List"] = _ => new ListReply { Tasks = { FakeHub.Info("DM-1") } } } };
        var (_, output, _) = await hub.RunAsync("list");
        Assert.Equal("tasks[1]{id,status,p,size,title}:\n  DM-1,open,P2,null,t\n", output);
    }

    [Fact]
    public async Task Ready_Truncated_SaysHowManyAreLeftOut_AndTheTotal()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["Ready"] = _ => new ReadyReply
                    { Tasks = { FakeHub.Info("DM-1"), FakeHub.Info("DM-2") }, Remaining = 17 }
            }
        };

        var (_, output, _) = await hub.RunAsync("ready", "--limit", "2");

        Assert.Equal(2, hub.One<ReadyRequest>("Ready").Limit);
        Assert.Equal("""
                     ready[2]{id,p,size,title}:
                       DM-1,P2,null,t
                       DM-2,P2,null,t
                     more: 17 not shown (19 in all) - aghub ready --limit 19

                     """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public async Task Ready_AtTheMaximum_NamesTheListThatPagesThroughAll()
    {
        var hub = new FakeHub
        { Replies = { ["Ready"] = _ => new ReadyReply { Tasks = { FakeHub.Info("DM-1") }, Remaining = 249 } } };
        var (_, output, _) = await hub.RunAsync("ready", "--limit", "200");
        Assert.EndsWith(
            "more: 249 not shown (250 in all) - 200 is the maximum; aghub list --status open pages through every open task\n",
            output);
    }

    [Fact]
    public async Task Ready_Complete_HasNoMoreLine()
    {
        var hub = new FakeHub { Replies = { ["Ready"] = _ => new ReadyReply { Tasks = { FakeHub.Info("DM-1") } } } };
        var (_, output, _) = await hub.RunAsync("ready");
        Assert.Equal("ready[1]{id,p,size,title}:\n  DM-1,P2,null,t\n", output);
    }

    [Fact]
    public async Task Find_Truncated_SaysHowManyAreLeftOut_AndTheTotal()
    {
        var hub = new FakeHub
        {
            Replies =
            {
                ["Find"] = _ => new FindReply
                {
                    Hits = { new SearchHit { DisplayId = "DM-1", Status = "open", Title = "a", Snippet = "s" } },
                    Remaining = 4
                }
            }
        };

        var (_, output, _) = await hub.RunAsync("find", "pipe acl", "--limit", "1", "--tasks-only");

        Assert.Equal(1, hub.One<FindRequest>("Find").Limit);
        Assert.EndsWith("more: 4 not shown (5 in all) - aghub find \"pipe acl\" --tasks-only --limit 5\n", output);
    }
}
using Grpc.Core;
using Microsoft.Data.Sqlite;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     A caller in a linked git worktree: the project comes from <c>project_dir</c> (the main checkout), the session
///     records <c>cwd</c>.
/// </summary>
public sealed class MemoryCoreWorktreeTests : MemoryCoreTestBase
{
    private string Worktree => Path.Combine(Root, "wt", "feature");

    private Envelope InWorktree(bool withProjectDir)
    {
        return new Envelope
        { Agent = "owner", Session = "s-wt", Cwd = Worktree, ProjectDir = withProjectDir ? Repo : "" };
    }

    [Fact]
    public async Task Worktree_WithProjectDir_SessionGetsTheRepositorysProject_AndKeepsItsRealCwd()
    {
        var s = await StartAsync();

        var capsule = await Hub(s)
            .SessionStart(new SessionStartRequest { Envelope = InWorktree(true), Source = "startup" }, Call());

        Assert.Equal("DM", capsule.ProjectKey);
        Assert.Equal((Worktree, true), await SessionRowAsync("s-wt"));
    }

    [Fact]
    public async Task Worktree_WithProjectDir_FactsAndBareTaskNumbersUseTheRepositorysProject()
    {
        var s = await StartAsync();
        await Hub(s).Add(new AddRequest { Envelope = Owner, ProjectKey = "DM", Title = "from the main checkout" },
            Call());

        var fact = (await Memory(s)
                .FactAdd(
                    new FactAddRequest
                    { Envelope = InWorktree(true), Type = "feedback", Text = "Worktrees share the project." },
                    Call()))
            .Fact;
        var shown = Assert.Single(
            (await Hub(s).Show(new ShowRequest { Envelope = InWorktree(true), Refs = { "1" } }, Call())).Items);
        var peek = await Hub(s).Capsule(new PeekCapsuleRequest { Envelope = InWorktree(true) }, Call());

        Assert.StartsWith("F-", fact.DisplayId, StringComparison.Ordinal);
        Assert.Equal("DM-1", shown.Task.DisplayId);
        Assert.Equal("DM", peek.ProjectKey);
    }

    [Fact]
    public async Task Worktree_WithoutProjectDir_NoProject_AsToday()
    {
        var s = await StartAsync();

        var capsule = await Hub(s)
            .SessionStart(new SessionStartRequest { Envelope = InWorktree(false), Source = "startup" }, Call());
        var refused = await Assert.ThrowsAsync<RpcException>(() =>
            Mapped(new FactAddRequest { Envelope = InWorktree(false), Type = "feedback", Text = "No project here." },
                Memory(s).FactAdd));

        Assert.False(capsule.HasProjectKey);
        Assert.Equal((Worktree, false), await SessionRowAsync("s-wt"));
        Assert.Contains("is in no registered repository", refused.Status.Detail, StringComparison.Ordinal);
    }

    /// <summary>Read past the module.</summary>
    private async Task<(string Cwd, bool HasProject)> SessionRowAsync(string key)
    {
        await using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await c.OpenAsync(Ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Cwd, ProjectId IS NOT NULL FROM sess_Session WHERE SessionKey = $k";
        cmd.Parameters.AddWithValue("$k", key);
        await using var r = await cmd.ExecuteReaderAsync(Ct);
        Assert.True(await r.ReadAsync(Ct));
        return (r.GetString(0), r.GetBoolean(1));
    }
}

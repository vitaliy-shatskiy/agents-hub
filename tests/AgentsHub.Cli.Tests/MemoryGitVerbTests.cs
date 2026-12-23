using AgentsHub.Cli.Verbs;

namespace AgentsHub.Cli.Tests;

public sealed class MemoryGitVerbTests
{
    private static GitStatusReply Reply(string problem, params (string Repo, string Head, string Problem)[] repos)
    {
        var reply = new GitStatusReply { Problem = problem };
        reply.Repositories.Add(repos.Select(r => new GitRepositoryStatus
        { Repository = r.Repo, Head = r.Head, Problem = r.Problem }));
        return reply;
    }

    [Fact]
    public void Usable_GitUsableEveryHeadRead_True()
    {
        var reply = Reply("", (@"C:\r", "0123abcd0123abcd0123abcd0123abcd0123abcd", ""));

        Assert.True(MemoryGitVerb.Usable(reply));
        Assert.Equal("git: usable\nC:\\r: HEAD 0123abcd0123abcd0123abcd0123abcd0123abcd\n", MemoryGitVerb.Text(reply));
    }

    [Fact]
    public void Usable_GitNotConfigured_FalseAndTheSentence()
    {
        var reply = Reply("no git path is configured: commits are not probed (git is never looked up on PATH)");

        Assert.False(MemoryGitVerb.Usable(reply));
        Assert.Equal("git: no git path is configured: commits are not probed (git is never looked up on PATH)\n",
            MemoryGitVerb.Text(reply));
    }

    [Fact]
    public void Usable_ARepositoryNotRead_False()
    {
        var reply = Reply("", (@"C:\a", "0123abcd0123abcd0123abcd0123abcd0123abcd", ""),
            (@"C:\b", "", @"git could not read the repository C:\b (git exit code 128)"));

        Assert.False(MemoryGitVerb.Usable(reply));
        Assert.EndsWith("C:\\b: git could not read the repository C:\\b (git exit code 128)\n", MemoryGitVerb.Text(reply),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Usable_ARepositoryWithNoCommitYet_TrueAndSaysSo()
    {
        var reply = Reply("", (@"C:\r", "", ""));

        Assert.True(MemoryGitVerb.Usable(reply));
        Assert.Equal("git: usable\nC:\\r: no commit yet\n", MemoryGitVerb.Text(reply));
    }

    [Fact]
    public void Usable_NoRepositoryConfigured_TrueAndSaysSo()
    {
        var reply = Reply("");

        Assert.True(MemoryGitVerb.Usable(reply));
        Assert.StartsWith("git: usable; no repository is configured", MemoryGitVerb.Text(reply), StringComparison.Ordinal);
    }
}

namespace AgentsHub.Cli.Tests;

public class WorktreePorcelainTests
{
    [Fact]
    public void Porcelain_BranchesDetachedAndBare()
    {
        const string porcelain = "worktree C:/repos/bare.git\r\nbare\r\n\r\n"
                                 + "worktree C:/repos/main\r\nHEAD 1111111111111111111111111111111111111111\r\nbranch refs/heads/main\r\n\r\n"
                                 + "worktree C:/wt/dm-12 fix\r\nHEAD 2222222222222222222222222222222222222222\r\nbranch refs/heads/feat/DM-12\r\n\r\n"
                                 + "worktree C:/wt/probe\r\nHEAD 3333333333333333333333333333333333333333\r\ndetached\r\n";

        var worktrees = HookCommand.ParsePorcelain(porcelain).Select(w => (w.Path, w.Branch));

        Assert.Equal([("C:/repos/main", "main"), ("C:/wt/dm-12 fix", "feat/DM-12"), ("C:/wt/probe", "")], worktrees);
    }
}
using System.CommandLine;
using AgentsHub.Contracts;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>memory git</c>: the service's own git checks and each configured repository's HEAD; read only. The installer
///     runs it after an upgrade. Exit 1 when git or a repository was not usable.
/// </summary>
public static class MemoryGitVerb
{
    public static Command Create(Bind bind)
    {
        var command = new Command("git",
            "Whether the hub's own git runs and reads each configured repository (its start-up checks, then HEAD); exit 1 names what does not");
        bind(command, false, async run =>
        {
            var reply = await run.Git.GitStatusAsync(new GitStatusRequest { Envelope = run.ReadEnvelope() },
                run.Call);
            await run.PrintAsync(reply, () => Text(reply));
            return Usable(reply) ? Exit.Ok : Exit.Refused;
        });
        return command;
    }

    public static bool Usable(GitStatusReply reply)
    {
        return reply.Problem.Length == 0 && reply.Repositories.All(r => r.Problem.Length == 0);
    }

    public static string Text(GitStatusReply reply)
    {
        if (reply.Problem.Length > 0)
            return $"git: {reply.Problem}\n";
        var lines = reply.Repositories.Select(r => r switch
        {
            { Problem.Length: > 0 } => $"{r.Repository}: {r.Problem}",
            { Head.Length: > 0 } => $"{r.Repository}: HEAD {r.Head}",
            _ => $"{r.Repository}: no commit yet",
        });
        return reply.Repositories.Count == 0
            ? "git: usable; no repository is configured (Memory:Roots:<i>:RepoPath)\n"
            : "git: usable\n" + string.Concat(lines.Select(l => l + "\n"));
    }
}

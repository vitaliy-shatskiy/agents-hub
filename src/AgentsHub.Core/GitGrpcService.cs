using AgentsHub.Graph.Indexing;
using Grpc.Core;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary>
///     The <c>HubGit</c> service: the service's own git checks and each configured repository's HEAD, never a repository a
///     request names. Read only; <paramref name="git" /> is null with memory off.
/// </summary>
public sealed class GitGrpcService(MemoryConfig config, GitProcess? git = null) : Wire.HubGit.HubGitBase
{
    public override async Task<Wire.GitStatusReply> GitStatus(Wire.GitStatusRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (git is null)
            throw new RpcException(new Status(StatusCode.Unimplemented,
                "memory is not enabled on this hub: set Memory:Enabled to true in the machine config and restart the hub"));
        IGitStatus status = new SourceHistory(git);
        var repositories = ConfiguredRepositories.Distinct(config.Roots.Select(x => x.RepoPath));
        var report = await status.ReadAsync(repositories, context.CancellationToken).ConfigureAwait(false);
        var reply = new Wire.GitStatusReply { Problem = report.Problem ?? "" };
        reply.Repositories.Add(report.Repositories.Select(h => new Wire.GitRepositoryStatus
        { Repository = h.Repository, Head = h.Head ?? "", Problem = h.Problem ?? "" }));
        return reply;
    }
}

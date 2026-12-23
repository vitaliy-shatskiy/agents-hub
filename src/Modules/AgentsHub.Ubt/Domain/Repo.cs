using System.Diagnostics.CodeAnalysis;
using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>A repository checkout of a project.</summary>
[LogEntity("repo")]
public sealed class Repo : ILogged, IOrgScoped, IProjectScoped
{
    /// <summary>Full path without a trailing separator; unique, case-insensitive.</summary>
    public string Path { get; set; } = "";

    // CA1056: git remotes such as git@host:owner/repo.git are not a Uri
    [SuppressMessage("Design", "CA1056", Justification = "a git remote in scp form is not a Uri; stored as git prints it")]
    public string? RemoteUrl { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
    public long ProjectId { get; set; }
}
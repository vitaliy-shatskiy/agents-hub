using System.CommandLine;
using AgentsHub.Contracts;

namespace AgentsHub.Cli.Verbs;

/// <summary><c>project add</c> and <c>repo add</c>: register projects and their repositories.</summary>
public static class ProjectVerbs
{
    public static Command Project(Bind bind)
    {
        var key = new Option<string>("--key")
        { Description = "Project key, e.g. DM (2-10 capitals and digits)", Required = true };
        var name = new Option<string>("--name") { Description = "Display name", Required = true };
        var path = new Option<string>("--path") { Description = "The project's repository directory", Required = true };
        var org = new Option<string>("--org")
        { Description = "Organisation name (default Personal, or Work with --work)" };
        var work = new Option<bool>("--work") { Description = "A work project (data class Work)" };
        var add = new Command("add", "Register a project with its repository (writes at once)")
            { key, name, path, org, work };
        bind(add, true, async run =>
        {
            var request = new ProjectAddRequest
            {
                Envelope = run.WriteEnvelope(), Key = run.Value(key)!, Name = run.Value(name)!,
                Org = run.Value(org) ?? "", Work = run.Value(work),
                RepoPath = Path.GetFullPath(run.Value(path)!, run.Cwd)
            };
            var reply = await run.Hub.ProjectAddAsync(request, run.Call);
            return await run.PrintAsync(reply, () => $"project: {reply.Project.Key}\n");
        });
        return new Command("project", "Projects") { add };
    }

    public static Command Repo(Bind bind)
    {
        var project = new Option<string>("--project") { Description = "Project key", Required = true };
        var path = new Option<string>("--path") { Description = "Repository directory", Required = true };
        var add = new Command("add", "Register another repository of a project (writes at once)") { project, path };
        bind(add, true, async run =>
        {
            var full = Path.GetFullPath(run.Value(path)!, run.Cwd);
            var reply = await run.Hub.RepoAddAsync(
                new RepoAddRequest { Envelope = run.WriteEnvelope(), ProjectKey = run.Value(project)!, Path = full },
                run.Call);
            return await run.PrintAsync(reply, () => $"repo: {full} -> {run.Value(project)}\n");
        });
        return new Command("repo", "Repositories") { add };
    }
}
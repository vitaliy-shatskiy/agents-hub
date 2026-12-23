using AgentsHub.Install.Schema;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The checks of a swap over the swap pipe of the private start; throws naming the first problem. Reads only: nothing
///     the new build writes on the owner's tasks may outlive a rollback.
/// </summary>
/// <param name="CopyBefore">The verified copy taken before the swap.</param>
/// <param name="Before">The schema of that copy.</param>
/// <param name="Expected">The preflight's migrated copy's schema, which the live database must have after the swap.</param>
public sealed record HubHealth(
    SwapContext Context,
    string BackupDir,
    string CopyBefore,
    SchemaSnapshot Before,
    SchemaSnapshot? Expected,
    bool AllowSchemaChange)
{
    /// <summary>Each a read verb of the CLI.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<string>> Reads = [["projects"], ["list", "--limit", "1"]];

    private static readonly string[] ReadVerbs = ["projects", "list", "show", "ready", "find", "capsule"];

    private static readonly string[] WorkerFiles =
        ["AgentsHub.Worker.Indexer.exe", "AgentsHub.Worker.Indexer.dll", @"runtimes\win-x64\native\onnxruntime.dll"];

    public async Task<IReadOnlyList<string>> VerifyAsync(HubRegistration next, string pipe, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(next);
        var machine = Context.Machine;
        var hub = new HubService(machine);
        await hub.WaitPipeAsync(pipe, ct).ConfigureAwait(false);
        var server = await hub.AssertOwnerAsync(pipe, Context.AccountSid, ct).ConfigureAwait(false);
        var servicePid = machine.Services.Query(HubService.Name)?.ProcessId;
        if (server.ProcessId != servicePid)
            throw new InvalidOperationException($"the pipe {pipe} is served by process {server.ProcessId}, not by the service's process {servicePid}");
        var running = machine.Processes.Find(server.ProcessId)?.ImagePath;
        if (!string.Equals(running, next.BinPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"the service runs {running}, not {next.BinPath}");
        var dir = next.Dir ?? Path.GetDirectoryName(next.BinPath) ?? "";
        List<string> lines = [await BuildLineAsync(dir, pipe, ct).ConfigureAwait(false)];
        foreach (var read in Reads)
        {
            if (!ReadVerbs.Contains(read[0], StringComparer.Ordinal))
                throw new InvalidOperationException($"aghub {string.Join(' ', read)} is not a read");
            await HubCli.CheckAsync(machine, Context.BinDir, dir, read, pipe, null, ct).ConfigureAwait(false);
        }

        lines.Add($"read: {string.Join(", ", Reads.Select(r => "aghub " + string.Join(' ', r)))} - ok");
        lines.AddRange(await CopyAfterAsync(dir, pipe, ct).ConfigureAwait(false));
        if (machine.Pipes.Exists(Context.PipeName))
            throw new InvalidOperationException($"the agents' pipe {Context.PipeName} is served during the swap-private start");
        lines.Add($"verified over the swap pipe {pipe}; the agents' pipe {Context.PipeName} is closed");
        return lines;
    }

    private async Task<string> BuildLineAsync(string dir, string pipe, CancellationToken ct)
    {
        var files = Context.Machine.Files;
        var core = files.ProductVersion(Path.Join(dir, "AgentsHub.Core.dll"));
        var cli = files.ProductVersion(Path.Join(dir, "cli", "aghub.dll"));
        var said = (await HubCli.CheckAsync(Context.Machine, Context.BinDir, dir, ["--version"], pipe, null, ct).ConfigureAwait(false)).Output.Trim();
        if (core is null || cli is null || !string.Equals(core, cli, StringComparison.Ordinal) || !said.Contains(cli, StringComparison.Ordinal))
            throw new InvalidOperationException($"the service's build is {core}, the CLI's {cli} (it says '{said}')");
        if (WorkerFiles.FirstOrDefault(f => files.Stat(Path.Join(dir, f)) is not { IsDirectory: false }) is { } missing)
            throw new InvalidOperationException($"{missing} is missing from {dir} (embedding would be unavailable)");
        var worker = files.ProductVersion(Path.Join(dir, "AgentsHub.Worker.Indexer.dll"));
        if (!string.Equals(worker, core, StringComparison.Ordinal))
            throw new InvalidOperationException($"the worker's build is '{worker}', not the core's '{core}' ({dir})");
        return $"version: service, CLI and Indexer worker are {core}";
    }

    private async Task<IReadOnlyList<string>> CopyAfterAsync(string dir, string pipe, CancellationToken ct)
    {
        var after = await VerifiedBackup.TakeAsync(Context.Machine, Context.BinDir, dir, BackupDir, pipe, ct).ConfigureAwait(false);
        var tasks = Context.Data.TaskCount(CopyBefore, after);
        if (tasks.Problem is { } fell)
            throw new InvalidOperationException($"{fell} (verified copies {CopyBefore}, {after})");
        // against the preflight's migrated copy, not the copy taken before
        var schema = SchemaCheck.Check(Expected, Context.Data.Schema(after), Before, AllowSchemaChange);
        if (schema is SchemaCheckRefused refused)
            throw new InvalidOperationException($"{refused.Reason} (verified copy {after})");
        return [$"tasks: {tasks.Before} before, {tasks.After} after", $"{schema.Text} (verified copy {after})"];
    }
}

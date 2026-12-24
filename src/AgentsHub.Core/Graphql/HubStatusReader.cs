using System.Reflection;
using AgentsHub.Contracts;
using AgentsHub.Core.Embedding;
using AgentsHub.Core.Queue;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;
using Path = System.IO.Path;

namespace AgentsHub.Core.Graphql;

/// <summary>Reads the status bar's state from the services that own it; nothing here writes.</summary>
public sealed class HubStatusReader(IServiceProvider services, QueueOptions queue, HubReader db)
{
    /// <summary>The key of the site's own eco signal (<c>Site:EcoFlagPath</c>, D127).</summary>
    public const string SiteEcoKey = "site";

    private static readonly string Version =
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ??
        "unknown";

    public async Task<HubStatus> ReadAsync(CancellationToken ct)
    {
        var backup = services.GetService<BackupService>() is { Enabled: true } b ? b.Status() : null;
        var backupState = BackupStateOf(backup, backup is null ? null : services.GetService<RestoreTest>()?.Last);
        IReadOnlyList<WorkerState> workers = services.GetService<WorkerActivator>() is { } indexer
            ? [new WorkerState("indexer", indexer.Awake)]
            : [];
        var eco = services.GetKeyedService<IEcoSignal>(SiteEcoKey)?.State is { Mode: not "normal" } state
            ? new EcoInfo(state.Since, state.Until)
            : null;
        var lastSeq = await db.ReadAsync(ChangeLogReader.NewestSeqAsync, ct).ConfigureAwait(false);
        return new HubStatus(Version, backupState, Queue(), workers, eco, lastSeq);
    }

    /// <summary>
    ///     The status bar's backup item: <paramref name="backup" /> null = backups off. A failed restore test makes it not ok,
    ///     with
    ///     its reason as the error unless the last attempt has a problem of its own.
    /// </summary>
    internal static BackupState BackupStateOf(BackupStatus? backup, RestoreTestResult? restore)
    {
        var last = backup?.Last;
        var restoreFailed = restore is { Outcome: RestoreTestResult.OutcomeFailed };
        var error = backup is null ? "backups are off"
            : backup.Problems.Count > 0 ? backup.Problems[0]
            : restoreFailed ? $"restore test failed: {restore!.Reason}"
            : null;
        return new BackupState(last is { Verified: true } ? last.At : null,
            last is { Verified: true } && backup!.Problems.Count == 0 && !restoreFailed,
            error,
            restore is null
                ? null
                : new RestoreTestState(restore.At, restore.Outcome, restore.Reason, restore.LastOkAt));
    }

    private QueueState Queue()
    {
        if (queue.Directory is not { } dir || !Directory.Exists(dir))
            return new QueueState(0, 0);
        int waiting = 0, rejected = 0;
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            if (QueuedWrite.IsQueueFile(name))
                waiting += Lines(file);
            else if (name.EndsWith(".rejected.jsonl", StringComparison.OrdinalIgnoreCase))
                rejected += Lines(file);
        }

        return new QueueState(waiting, rejected);
    }

    private static int Lines(string file)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete));
            var n = 0;
            while (reader.ReadLine() is { } line)
                if (line.Length > 0)
                    n++;
            return n;
        }
        catch (IOException)
        {
            return 0; // replayed and removed meanwhile
        }
    }
}

using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     Undoes a first install from its journal, newest first. An object found before the run is kept; one not found is
///     probed again and removed only when it exists now. A failed undo or an unknown kind is a REMAINS line (default deny).
/// </summary>
public sealed class FirstInstallUndo(InstallMachine machine, GrantPlaces places, FirstInstallJournal journal)
{
    private static readonly Dictionary<string, Func<FirstInstallUndo, JournalObject, Task<IReadOnlyList<string>>>> Undos =
        new(StringComparer.Ordinal)
        {
            [ObjectKinds.Account] = (u, o) => Task.FromResult(u.Account(o)),
            [ObjectKinds.Rights] = (u, o) => Task.FromResult(u.Rights(o)),
            [ObjectKinds.Directory] = (u, o) => Task.FromResult(u.Directory(o)),
            [ObjectKinds.Entries] = (u, o) => Task.FromResult(u.Entries(o)),
            [ObjectKinds.EventSource] = (u, o) => Task.FromResult(u.EventSource(o)),
            [ObjectKinds.Service] = (u, o) => u.ServiceAsync(o, true),
            [ObjectKinds.Started] = (u, o) => u.ServiceAsync(o, false),
            [ObjectKinds.Link] = (u, o) => Task.FromResult(u.Link(o)),
            [ObjectKinds.Grants] = (u, o) => Task.FromResult(u.Grants(o)),
            [ObjectKinds.Security] = (u, o) => Task.FromResult(u.Security(o)),
        };

    /// <summary>Why the object is not this run's own; a kind with no row here is refused (default deny).</summary>
    private static readonly Dictionary<string, Func<FirstInstallUndo, JournalObject, string?>> Owns = new(StringComparer.Ordinal)
    {
        [ObjectKinds.Account] = (u, o) => u.Is(o.Target, u.Scope?.Account, "the configured account"),
        [ObjectKinds.Rights] = (u, o) => u.OfTheAccount(o.Target),
        [ObjectKinds.Directory] = (u, o) => u.PathRefusal(o.Target),
        [ObjectKinds.Entries] = (u, o) => u.PathRefusal(o.Target) ?? u.OfTheAccount(o.Sid),
        [ObjectKinds.EventSource] = (u, o) => u.Is(o.Target, Plan.RegisteredService.EventSource, "the hub's event source"),
        [ObjectKinds.Service] = (u, o) => u.Is(o.Target, HubService.Name, "the hub's service"),
        [ObjectKinds.Started] = (u, o) => u.Is(o.Target, HubService.Name, "the hub's service"),
        [ObjectKinds.Link] = (u, o) => u.PathRefusal(o.Target),
        [ObjectKinds.Grants] = (u, o) => u.PathRefusal(o.Target),
        [ObjectKinds.Security] = (u, o) => u.PathRefusal(o.Target),
    };

    /// <summary>With no scope, nothing is undone.</summary>
    public FirstInstallScope? Scope { get; init; }

    /// <summary>The journal is deleted only when no line is REMAINS.</summary>
    /// <remarks>Compensation takes no cancellation: a kill only leaves the journal for the next run.</remarks>
    public async Task<IReadOnlyList<string>> RunAsync()
    {
        List<string> lines = [];
        foreach (var item in journal.Steps.Reverse().SelectMany(s => s.Objects.Reverse()))
            lines.AddRange(await OneAsync(item).ConfigureAwait(false));
        if (lines.Exists(VerbRun.IsRemains))
        {
            lines.Add($"the journal {journal.Path} stays: the next run finishes the undo");
            return lines;
        }

        try
        {
            journal.Delete();
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            lines.Add($"REMAINS: the journal {journal.Path} ({e.Message.Trim()}): the next run finds nothing left to undo and removes it");
        }

        return lines;
    }


    private async Task<IReadOnlyList<string>> OneAsync(JournalObject item)
    {
        if (!Undos.TryGetValue(item.Kind, out var undo))
            return [$"REMAINS: {item.Kind} {item.Target}: no undo for this kind, kept as it is"];
        try
        {
            if ((Owns.TryGetValue(item.Kind, out var owns) ? owns(this, item) : "no scope rule for this kind") is { } foreign)
                return [$"REMAINS: {item.Kind} {item.Target}: not this run's own ({foreign}): kept as it is"];
            return await undo(this, item).ConfigureAwait(false);
        }
        catch (Exception e) when (PortFailure.Is(e) || e is FormatException or TimeoutException or ArgumentException)
        {
            return [$"REMAINS: {item.Kind} {item.Target} ({e.Message.Trim()})"];
        }
    }

    private static string Kept(JournalObject item)
    {
        return $"kept: {item.Kind} {item.Target} (it was there before this run)";
    }

    private IReadOnlyList<string> Account(JournalObject item)
    {
        if (item.Existed)
            return [Kept(item)];
        if (machine.Accounts.Find(item.Target) is null)
            return [];
        machine.Accounts.Delete(item.Target);
        return [$"undone: account {item.Target} deleted"];
    }

    /// <summary>The port removes all of a SID's rights or none, so all are removed and each recorded one granted again.</summary>
    private IReadOnlyList<string> Rights(JournalObject item)
    {
        var accounts = machine.Accounts;
        var before = item.BeforeOrEmpty;
        if (AccountSteps.Rights.All(r => before.Contains(r, StringComparer.Ordinal)))
            return [Kept(item)];
        if (SameRights(accounts.Rights(item.Target), before))
            return [];
        accounts.RemoveAllRights(item.Target);
        foreach (var right in before)
            accounts.AddRight(item.Target, right);
        if (!SameRights(accounts.Rights(item.Target), before))
            return [$"REMAINS: the rights of {item.Target} are not as they were before this run"];
        return [before.Count == 0
            ? $"undone: the logon rights of {item.Target} revoked"
            : $"undone: the rights of {item.Target} put back as they were"];
    }

    private static bool SameRights(IReadOnlyList<string> now, IReadOnlyList<string> before)
    {
        return now.Count == before.Count && now.All(r => before.Contains(r, StringComparer.Ordinal));
    }

    private IReadOnlyList<string> Directory(JournalObject item)
    {
        if (item.Existed)
            return [Kept(item)];
        if (machine.Files.Stat(item.Target) is null)
            return [];
        if (!Holds(item.Target, journal.Path))
        {
            machine.Files.DeleteTree(item.Target);
            return [$"undone: {item.Target} deleted"];
        }

        // the journal lies in it: it and its directories go last, when the undo is done
        DeleteAllBut(item.Target, journal.Path);
        return [$"undone: {item.Target} emptied (the journal goes last)"];
    }

    private void DeleteAllBut(string dir, string keep)
    {
        foreach (var entry in machine.Files.List(dir))
        {
            if (string.Equals(entry, keep, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Holds(entry, keep))
                DeleteAllBut(entry, keep);
            else if (machine.Files.Stat(entry) is { IsDirectory: true, IsReparsePoint: false })
                machine.Files.DeleteTree(entry);
            else
                machine.Files.Delete(entry);
        }
    }

    private static bool Holds(string dir, string path)
    {
        return path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<string> Entries(JournalObject item)
    {
        var acl = machine.AccessControl;
        var sid = item.Sid ?? throw new FormatException($"the entries of {item.Target} name no SID");
        if (machine.Files.Stat(item.Target) is null || acl.Read(item.Target) is not { } facts)
            return [];
        var before = item.BeforeOrEmpty.Select(EntryText.Parse).ToList();
        if (EntryText.Own(facts.Dacl, sid).SequenceEqual(before))
            return [];
        acl.RemoveAll(item.Target, sid);
        foreach (var entry in before)
            acl.Grant(item.Target, entry);
        if (!EntryText.Own(acl.Read(item.Target)?.Dacl, sid).SequenceEqual(before))
            return [$"REMAINS: the entries of {sid} on {item.Target} are not as they were before this run"];
        return [before.Count == 0
            ? $"undone: the entries of {sid} on {item.Target} removed"
            : $"undone: the entries of {sid} on {item.Target} put back as they were"];
    }

    private IReadOnlyList<string> EventSource(JournalObject item)
    {
        if (item.Existed)
            return [Kept(item)];
        if (!machine.EventLog.SourceExists(item.Target))
            return [];
        machine.EventLog.DeleteSource(item.Target);
        return [$"undone: event source {item.Target} deleted"];
    }

    private async Task<IReadOnlyList<string>> ServiceAsync(JournalObject item, bool delete)
    {
        if (item.Existed)
            return [Kept(item)];
        var services = machine.Services;
        if (services.Query(item.Target) is not { } facts)
            return [];
        List<string> lines = [];
        if (facts.State != ServiceState.Stopped)
        {
            // compensation runs to its end: no cancellation
            await new HubService(machine).StopAsync(CancellationToken.None).ConfigureAwait(false);
            lines.Add($"undone: service {item.Target} stopped");
        }

        if (!delete)
            return lines;
        services.Delete(item.Target);
        lines.Add($"undone: service {item.Target} deleted");
        return lines;
    }

    private IReadOnlyList<string> Link(JournalObject item)
    {
        var current = machine.Links.Read(item.Target);
        if (!item.Existed)
        {
            if (current is null)
                return [];
            machine.Links.Delete(item.Target);
            return [$"undone: {item.Target} deleted"];
        }

        var before = item.BeforeOrEmpty.Count > 0 ? item.BeforeOrEmpty[0] : throw new FormatException($"{item.Target}: no target recorded");
        if (current is not null && string.Equals(current.Target, before, StringComparison.OrdinalIgnoreCase))
            return [Kept(item)];
        var binDir = Path.GetDirectoryName(item.Target) ?? item.Target;
        return CurrentLink.Set(machine, binDir, before) is { } refused
            ? [$"REMAINS: {item.Target} is not pointed back at {before}: {refused}"]
            : [$"undone: {item.Target} points at {before} again"];
    }

    /// <summary>Removes only the install log's rows this run added.</summary>
    private IReadOnlyList<string> Grants(JournalObject item)
    {
        if (machine.Files.Stat(item.Target) is null)
            return [];
        var before = item.BeforeOrEmpty.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var log = InstallLog.Read(machine.Files, item.Target);
        var run = GrantRemover.Remove(new GrantGuard(machine, places), log, r => !before.Contains(GrantStep.RowKey(r)), true);
        return [.. run.Lines.Select(l => VerbRun.IsRemains(l) ? l : $"undone: {l}")];
    }

    private IReadOnlyList<string> Security(JournalObject item)
    {
        return FoundSecurity.Undo(machine, item);
    }

    private string? Is(string target, string? expected, string what)
    {
        if (Scope is null)
            return "no scope given";
        return string.Equals(target, expected, StringComparison.OrdinalIgnoreCase) ? null : $"not {what}";
    }

    private string? PathRefusal(string path)
    {
        return Scope is null ? "no scope given" : Scope.PathRefusal(path, places);
    }

    /// <summary>A SID is the account's only while the configured account exists and has it.</summary>
    private string? OfTheAccount(string? sid)
    {
        if (Scope is null)
            return "no scope given";
        return machine.Accounts.Find(Scope.Account) is { } account && string.Equals(account.Sid, sid, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"not the SID of the account {Scope.Account}";
    }
}

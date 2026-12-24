using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.FirstInstall;

/// <summary>The shared state of one applied first install.</summary>
internal sealed class FirstInstallRun(InstallMachine machine, FirstInstallRequest request, FirstInstallJournal journal)
{
    public InstallMachine Machine { get; } = machine;

    public FirstInstallRequest Request { get; } = request;

    public FirstInstallJournal Journal { get; } = journal;

    public ResolvedOptions Options => Request.Plan.Options;

    public List<string> Lines { get; } = [];

    /// <summary>Made by the account step, passed to the service step, zeroed when the run ends.</summary>
    public AccountPassword? Password { get; set; }

    /// <summary>Set by the account step.</summary>
    public string AccountSid { get; set; } = "";

    /// <summary>The published version directory, set by the publish step.</summary>
    public string Stage { get; set; } = "";

    public GrantGuard Guard => new(Machine, Request.Places);

    /// <summary>True when the entry exists and the journal did not make it for itself: the run found it.</summary>
    public bool Found(string path)
    {
        return Machine.Files.Stat(path) is not null && !Journal.MadeItself(path);
    }

    /// <summary>
    ///     The directory as found, or, when it is missing, the outermost of the missing directories above it: making it makes
    ///     them all, so its undo removes them all.
    /// </summary>
    public JournalObject Directory(string path)
    {
        if (Found(path))
            return new JournalObject(ObjectKinds.Directory, path, true);
        var outermost = path;
        for (var parent = System.IO.Path.GetDirectoryName(outermost);
             parent is not null && Machine.Files.Stat(parent) is null;
             parent = System.IO.Path.GetDirectoryName(parent))
            outermost = parent;
        return new JournalObject(ObjectKinds.Directory, outermost, false);
    }

    /// <summary>The account's own entries on the path before the step, for an exact put-back.</summary>
    public JournalObject Entries(string path)
    {
        var own = EntryText.Own(Machine.AccessControl.Read(path)?.Dacl, AccountSid);
        return new JournalObject(ObjectKinds.Entries, path, true, AccountSid, [.. own.Select(EntryText.Format)]);
    }
}

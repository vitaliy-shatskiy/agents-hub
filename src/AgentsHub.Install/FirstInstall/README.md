# FirstInstall

`FirstInstaller.RunAsync` applies a first install from the `InstallPlan` of a `Planned` first-install outcome, with a write-ahead journal that undoes a failed or killed run (D2). The verb calls `FinishCutRunAsync` before it plans: a cut run left a service behind, which the planner would take for an upgrade.

## Order (`FirstInstallSteps.Order`, one row per step)

account, account rights, data directory, backup directory (outside only), queue, hook journal, publish (`Publish/HubPublisher`), event source, service (create, delayed start read back, failure actions 5 s, 5 s, 60 s reset 86400 s, then Environment: the image path is registered before it), start, pipe served (30 s on `InstallMachine.Time`), pipe owner = the account, `bin\current` (`CurrentLink`) and the CLI path check, grants (`Grants/GrantPlanner` planned again for the real SID, then applied), site probe. Then the journal is deleted and retention runs (`Retention/BinRetention.AfterFirstInstall`, best effort, never a failure), and `bin\current\cli` goes at the end of the machine Path ([PathEntry](../PathEntry/README.md)): never undone, never a failure, left out with `--no-path`.

## Journal invariants

- `%ProgramData%\AgentsHub\install\first-install.json` (`FirstInstallRequest.JournalPath`). That lies in the default data directory: the journal records the directories it made for itself (`made`), so a data directory it made is not taken for one the run found, and a directory undo that holds the journal empties it around the journal; the journal and its own directories go last.
- Per step: probe every object it may make, write the intent (objects with `existed` and what they held before), run, write done. A kill between them leaves the intent: the undo probes again, so a half-done step is undone the same way.
- Undo: steps newest first, objects newest first (`FirstInstallUndo`, one function per kind). Found = kept and named. Not found = removed only if it exists now. Account: its rights first (all removed, then the recorded ones granted again: the port removes all or none), then the user; a found account (left by an uninstall) is kept, its password reset stays. Service: stopped (`Upgrade/HubService`, 30 s), then deleted. Directories this run made: deleted whole; a found data or backup directory is kept, and the owner and access list of every entry of its tree (`FoundSecurity`, recorded in the intent before the close) are written back. The account's own entries on the queue and hook journal: put back exactly as recorded. Grants: the install-log rows this run added, removed by `GrantRemover`. `bin\current`: deleted, or pointed back where it pointed.
- An undo that fails is a `REMAINS` line, exit 1, and the journal stays for the next run; an unreadable journal blocks with exit 2, the file named, nothing changed; an unknown kind is kept and named (default deny).
- A cancellation is a kill: rethrown, nothing undone, the journal stays.
- Trust: `Begin` closes the journal directory it makes to SYSTEM and Administrators; `Read` never parses a journal whose file or directory anyone else owns or may write (`Grants/WriteAccess`): exit 2, the file named, nothing changed. The undo touches only what `FirstInstallScope` (from the configuration, never the journal) names: the account and its SID, the hub's service and event source, paths equal to, below or above (made on the way) a configured directory, never at or above a protected place or a drive root; anything else is a `REMAINS` line, kept.
- A journal whose every step is done (only its delete was cut) is removed, never undone.

## Seams

| Seam | Why not the port |
|---|---|
| `ISiteProbe` | HTTP to the site's healthz page |
| `ICliPathCheck` | the write-access check of the CLI path, implemented by `AgentsHub.Cli` |

The password (`AccountPassword`) lives in unmanaged memory and reaches the port only as a stack copy zeroed after each call.

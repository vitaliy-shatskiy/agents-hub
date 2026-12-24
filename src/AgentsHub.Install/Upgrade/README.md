# Upgrade

The upgrade with `--apply` and its swap, rollback, open and repair. The verb calls `HubUpgrade.RunAsync` with the planner's `InstallPlan`, the machine port and `UpgradeSeams` (the feature steps, the SQLite reads, the journal state read, the command names).

| File | What it does |
|---|---|
| `HubUpgrade` | the order: repair check, verified backup, publish, preflight, grants, swap, site, git |
| `HubSwap` | the only stopped window: journal, stop, snapshot, private registration, start, verify, `current`, commit, open |
| `SwapRestore` | the rollback before the commit: stop (120 s), exit, data restore unless guarded, previous registration, `current` back, 3 starts |
| `SwapOpen` | the open of a committed swap: stop, published registration, start, agents' pipe, journal removed |
| `SwapRepair` | what a run finds: repair, open, blocked or nothing, by `SwapJournal.Read`'s state |
| `DataRestore`, `RestoreGuard`, `SwapSnapshot` | the snapshot, its restore into `data\` with the live set kept in `failed-swap\`, and the guard |
| `RegistrationWriter`, `CurrentLink` | the one writer of the registration; the `bin\current` junction |
| `VerifiedBackup`, `HubPreflight`, `HubHealth`, `HubCli` | the backup checks, the migration on a copy, step 6 over the swap pipe, the sanitised child runs |
| `SwapJournalFile`, `SharingRetry` | the journal, its commit mark and their removal through the port |
| `IUpgradeSteps`, `IUpgradeDatabase`, `SqliteUpgradeDatabase` | the seams: publish, grants, site, git, CLI path; the reads on copies |

## Invariants

- Nothing is published, granted, stopped or replaced without a verified backup: a copy the running hub reported, directly in its backup directory, written by this call (2 s allowed).
- The journal is written before anything stops, and rewritten with `snapshot` and `started` before the private registration: from there on the service manager may start the new build.
- The private registration writes the Environment (with exactly one `Hub__Swap=<id>`) before the image; every other registration writes the image first. A power loss between the two never starts the new image public.
- Before the commit mark, any failure or cancellation restores (the restore runs on `CancellationToken.None`); after it nothing restores data: a failed open is `Unopened` and the next run only opens.
- The data restore never deletes a database file: the live set moves to `failed-swap\<id>\` (or `<id>-<n>\`), which nothing prunes; the writes it accepted since the snapshot are counted (a failed count is a line, never 0) and above 0 an `ALARM` line names where they are. A restore that fails leaves the service stopped with the journal.
- `preswap\` keeps its 2 newest snapshots besides the new one; that prune is the installer's one deletion of database copies.
- The journal's state comes only from `SwapJournal.Read` (through `IPlanReads`); a journal whose entry cannot be read starts a stopped service on what is registered and ends the run (default-deny).
- Every wait runs on `InstallMachine.Time`: stop 30 s, restore stop 120 s every 250 ms, process exit 60 s on its handle, pipe 30 s, pipe connect 2 s, preflight 600 s, sharing retry 5 s.

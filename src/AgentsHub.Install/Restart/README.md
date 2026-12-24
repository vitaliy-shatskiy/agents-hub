# Restart (`Restart/`)

`aghub install restart [--wipe-data]`: restarts the installed service and checks it serves its pipe again; with the wipe, on an empty database.

| File | What |
|---|---|
| `HubRestart` | the run in its order, the option refusals, the backup over the service's pipe |
| `DatabaseWipe` | the database path checks and the four-file set, and its delete |
| `RestartOptions`, `VerbRun` | the request; the result is the shared `VerbRun` (exit 0 / 1 / 2 and every line) |

## Invariants

- Order: options -> registration (image, account, pipe) -> with the wipe: database path -> verified backup (unless `--no-backup`) -> stop (30 s) -> delete the database file set -> start -> pipe served (30 s) -> pipe owned by the account -> version printed.
- Nothing stops before every check passed: the wipe without its confirm flag, a database outside the service's `<DataDir>\data`, that directory a link, one of the four files a link or a directory, no backup directory, no CLI, a copy not verified, not in the backup directory or older than the call - each refused with nothing changed.
- The copy is the SERVICE's: the CLI runs with the service's pipe pinned, and only a CLI under `<DataDir>\bin` with no link on its way (`CliTrust`); another is refused with exit 2.
- The wipe deletes exactly `<name>.db`, `-wal`, `-shm`, `-journal`; every other file (a `.bak`, the backups, binaries, secrets, the queue) stays.
- Once the stop was attempted, a failed step says the service may be stopped and to run the restart again.

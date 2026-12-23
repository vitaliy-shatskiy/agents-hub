# Uninstall (`Uninstall/`)

`aghub install uninstall`: removes what the installer installed.

| File | What |
|---|---|
| `HubUninstall` | the run: reads, the flip check, the dry run, the apply order, the verify |
| `UninstallHold` | what a record left in the install log keeps: the account and `<DataDir>` |
| `UninstallOptions`, `VerbRun` | the request; the result is the shared `VerbRun` (exit 0 / 1 / 2 and every line) |

## Invariants

- Order: read the registration (the backup directory) and the install log -> ask the hub about every flip grant -> dry run, or: stop and delete the service -> event source -> `bin\current` -> the logged grants -> the holds -> with `--remove-account`: queue access, hook journal read grant, LSA rights, profile, user -> with `--remove-data`: `<DataDir>` -> verify.
- Default deny: a registration or install log that cannot be read blocks the run, exit 2, nothing changed. A flip grant the hub does not prove unflipped refuses the run before anything stops, exit 1, nothing changed, unless `--keep-flip-grants` (`KeepFlipGrants.Filter`: every flip grant and every grant on its directory or above stays with its record).
- Only the logged grants go, through `GrantRemover`: a read row is revoked exactly, a flip row through `FlipRestore.Revoker`, never as a read. A row that cannot be removed stays in the log and is a REMAINS line, and so does a flip row whose directory is gone (a moved tree keeps its Modify entry); a read row on a gone path drops.
- While the log holds a record, `--remove-account` keeps the account and `--remove-data` keeps `<DataDir>`: both REMAINS, exit 1.
- The account goes only when it is the installer's (its description, not the current user, not in Administrators); else `FAILED step 'account'`, nothing of it touched. A profile whose hive is loaded is REMAINS; the run after a reboot finds it by its folder.
- `--remove-data` refuses (exit 2, nothing changed) unless `<DataDir>` is the installer's: the registered `Hub__DataPath` lies in its `data\` (`HubLines.DataDirOf`: a database anywhere else names no directory), or it holds `bin\` and `data\`. The verb derives `<DataDir>` the same way and blocks without `--data-dir` when the registration names none.
- Nothing outside what is asked: without `--remove-data` the data and the version directories stay; a backup directory outside `<DataDir>` is never deleted, it is named.
- A re-run is harmless: every step acts only on what still exists; exit 0 with what is kept named, or 1 with what remains.

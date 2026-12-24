# Uninstall (`Uninstall/`)

`aghub install uninstall`: removes what the installer installed.

| File | What |
|---|---|
| `HubUninstall` | the run: reads, the flip check, the dry run, the apply order, the verify |
| `DataDirRefusal` | which directory `--remove-data` never deletes |
| `UninstallHold` | what a record left in the install log keeps: the account and `<DataDir>` |
| `UninstallKeeps` | what stays because no flag asked for it, with the flags; the user's own directory; said by the dry run and the run |
| `UninstallOptions`, `VerbRun` | the request; the result is the shared `VerbRun` (exit 0 / 1 / 2 and every line) |

## Invariants

- Order: read the registration (the backup directory) and the install log -> ask the hub about every flip grant -> dry run, or: stop the service -> the machine Path entry -> delete the service -> event source -> `bin\current` -> the logged grants -> the holds -> with `--remove-account`: queue access, hook journal read grant, LSA rights, profile, user -> with `--remove-data`: `<DataDir>` -> verify.
- The Path entry goes while the registration still names `<DataDir>`: a run cut in between is found again without `--data-dir`. When the delete of the service then fails, a REMAINS line says that the hub is registered but not on Path.
- A run that ends early (`FAILED step`) names what remains as well.
- Default deny: a registration or install log that cannot be read blocks the run, exit 2, nothing changed. A flip grant the hub does not prove unflipped refuses the run before anything stops, exit 1, nothing changed, unless `--keep-flip-grants` (`KeepFlipGrants.Filter`: every flip grant and every grant on its directory or above stays with its record).
- Only the logged grants go, through `GrantRemover`: a read row is revoked exactly, a flip row through `FlipRestore.Revoker`, never as a read. A row that cannot be removed stays in the log and is a REMAINS line, and so does a flip row whose directory is gone (a moved tree keeps its Modify entry); a read row on a gone path drops.
- While the log holds a record, `--remove-account` keeps the account and `--remove-data` keeps `<DataDir>`: both REMAINS, exit 1.
- A machine Path that cannot be read or written, or is no text value, is REMAINS, exit 1, and `<DataDir>` stays: its `bin\current\cli` may still be on Path, and any user could make a deleted directory again. The line names `--data-dir` when `<DataDir>` is not the default: the registration is gone by the next run.
- The account goes only when it is the installer's (its description, not the current user, not in Administrators); else `FAILED step 'account'`, nothing of it touched. Windows keeps the hive of an account that ran a service loaded until it restarts (measured: no process, no logon session, `UnloadUserProfile` changes nothing), so the profile of a hub that ran stays: a line with the Windows command that removes it after the restart, by SID, exit 0. A later `--remove-account` also removes the profiles earlier uninstalls left (`OrphanProfiles`). A profile Windows refuses to delete is REMAINS, exit 1, and the run goes on.
- `--remove-data` refuses (exit 2, nothing changed) unless `<DataDir>` is the installer's: the registered `Hub__DataPath` lies in its `data\` (`HubLines.DataDirOf`: a database anywhere else names no directory), or it holds `bin\` and `data\` with `install-log.json` or `data\hub.db`. A drive root, a link and a directory that is or contains a profile or a system folder are refused even when registered. What a half-finished removal left may carry no mark any more: the refusal says to delete it by hand. The verb derives `<DataDir>` the same way and blocks without `--data-dir` when the registration names none.
- `--remove-data` works for an `aghub` that runs from `<DataDir>` (the one on `Path`): Windows refuses to delete a loaded file, so `IFiles.RemoveTree` moves the files only this process holds to a new `<DataDir>.removed-<id>` beside it, closed like `<DataDir>`, and has Windows delete that at its next restart. Nothing below `<DataDir>` is ever set to be deleted later: a new install before the restart would lose its files. This is done, exit 0, and named. A refused restart deletion is REMAINS, exit 1, whatever a later try finds (`TreeRemoval.Unscheduled`).
- A file another program holds is not moved: it is REMAINS with the program and its process id after `SharingRetry.Limit`, exit 1, and `<DataDir>` is then deleted by hand, since no `aghub` is left. A `<DataDir>` kept on purpose (the machine Path, the install log) never gets that advice.
- A cancel never loses the lines: during the wait for a held file it ends the wait, during the stop of the service it ends the run, exit 1.
- Nothing outside what is asked: without `--remove-data` the data and the version directories stay; a backup directory outside `<DataDir>` is never deleted, it is named.
- A re-run is harmless: every step acts only on what still exists; exit 0 with what is kept named, or 1 with what remains.

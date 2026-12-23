# Flip grants (`Flip/`)

Modify for the hub account on ONE memory directory a flip writes, its removal from its record, and the repair of an entry the removal left.

| File | What |
|---|---|
| `FlipGrants` / `FlipGrantRun` | plan, check, apply (`flip-grant`) |
| `FlipRevokeRun` / `FlipRestore` | `flip-revoke`; `FlipRestore.Revoker(guard)` is the `GrantRemover.FlipRevoke` the uninstall passes too |
| `RestoreAccessRun` / `FlipAcceptRun` / `RecordedLookup` | `restore-access` writes one recorded entry back; `flip-accept` drops it from the record |
| `FlipState`, `FlipAsk` | the hub's proof that a directory is unflipped (`aghub memory flipped --dir`: 0 only) |
| `FlipRecord`, `RecordedEntry` | the `before`/`after` fields of a flip row |
| `FlipTree`, `FlipResidue`, `FlipSddl` | the tree walk (links as themselves), the sweep, SDDL text read without a Windows call |
| `KeepFlipGrants` | the uninstall's `--keep-flip-grants` selection |

## Invariants

- The flip works on SDDL text, the form its record keeps: the grant writes the directory's list with Modify merged into the account's own entry (`WritePropagated`, the children follow); the record and every compare use the port's rendered SDDL.
- Grant order: guard again -> the tree read whole (an entry that cannot be read refuses it, nothing recorded) -> an earlier row of the directory replaced -> row logged `pending` with `before` -> the write -> read back (the own Modify entry must be there) -> `after` recorded, row `applied`. A grant is refused while anything under the directory is the account's or gives it a write right, and on a Modify no record covers.
- Revoke order: the hub's proof (0 only; 3, any other exit, a throw: exit 1, nothing changed) -> the lock -> the directory's recorded list propagated (only from the list after the grant; already the one before: goes on) -> each recorded entry whose list differs written as stored -> owners back -> the sweep. Never written: an entry whose protection or own entries changed while flipped, a recorded path outside its directory, behind a link now, or a directory behind a link. Each is a REMAINS line; the record stays until a removal ends clean.
- Default deny: an entry that cannot be read or listed, or SDDL this reader does not know, is named, never skipped; a recorded directory that is gone keeps its record (exit 1).
- Every verb: an empty value or a relative path exits 2 before anything is read; with `--apply` the work runs under the install lock on the log read under it.
- No message prints a command line with a raw path to paste: paths in messages go through `PathData.Format`; the only icacls text is the plan's grant line.

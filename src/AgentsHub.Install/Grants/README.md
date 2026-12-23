# Grants (`Grants/`)

The read grants the installer makes and removes, and the install log that records them (`<DataDir>\install-log.json`).

| File | What |
|---|---|
| `GrantPlanner` | `Plan(options, guard)` -> `GrantPlan` (sections, stale rows, `Lines`, `RootLines`, `Blocked`), changes nothing; `Apply(plan, options, guard)` -> `GrantRun` |
| `GrantGuard` | the refusal every grant passes; `GrantPlaces` the protected directories and profile roots it compares |
| `GrantApplier` / `GrantRemover` | apply planned read grants through the log; remove logged rows a filter selects |
| `InstallLog`, `GrantRow`, `GrantSpec` | the log file, its rows kept with every field they were read with, the closed spec table |
| `MemoryRootGrants`, `AgentUsageGrant`, `EcoFolderGrant`, `OwnerBinGrant`, `RepoGrants`, `GitPathCheck`, `HookJournalGrant` | one section each |

## Invariants

- Order of one grant: guard again (just before the change) -> row logged `pending` -> the grant -> read back (the holder's own entry must be there) -> row `applied`. A row is never marked applied without the read-back; a refused grant writes no row.
- Order of the sections on apply: memory roots, stale agent usage rows removed, agent usage, eco folder (create, close, grant), owner bin, stale repository rows removed, repositories. The hook journal grant is the directories step's (`HookJournalGrant.Apply`), replacing the account's entries and not logged.
- A plan with a blocked line changes nothing. The option refusals (eco flag, agent usage, hook journal, git path) are checked before anything else is planned.
- Removal: newest row first, each read back; a gone path drops a read row only (a flip row stays and is named: a moved tree keeps its Modify entry; a row the table cannot read stays too); a row whose revoke throws (anything but a cancellation) stays with a `REMAINS` line and the rest go on; the log is saved in a finally, the file goes with its last row.
- A replacing grant or a removal of an account's entries takes its allow entries only: its deny entries stay (icacls `/grant:r`, `/remove:g`).
- A first install (`GrantOptions.BinMadeByRun`) plans the owner's grant on a missing `bin` as made after the publish, never a block; an upgrade's missing `bin` blocks.
- Default deny: a spec string not in `GrantSpec`'s table, or a right that does not match its spec, is never revoked by guesswork (REMAINS); a Modify row is the flip verbs' (`GrantRemover.FlipRevoke`), kept untouched without one; a reparse point that is not proven to resolve to itself is a link.
- No plan gives the hub account a write right: its Modify comes only from the flip verbs. Closing the eco folder gives Modify to the owner's user.
- Optional sections: no agent usage snapshot or eco flag path = no plan, no grant, no row, no default path.
- Log rows are written back with every field they were read with, in order, also fields this code does not know (`keepRead`).

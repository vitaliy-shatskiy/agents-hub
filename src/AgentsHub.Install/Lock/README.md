# Lock

`InstallLock`: one install run at a time on a data directory (`<DataDir>\install.lock`), since two runs would share one swap journal.

## Invariants

- Taken by create-new only: of two runs that start together exactly one makes the file.
- The holder is judged by the recorded pid and start time against the running process of that id: gone, or started a second or more apart (a reused id), is stale and taken over; two tries, then `could not be taken`.
- An unreadable lock (a run killed while writing it) is held for 60 s after its last write, on the machine's clock, then stale.
- Released only by its own holder: `Exit` leaves another run's lock alone.
- The preflight reads the holder (a live one is a blocked line); the apply path takes it after the preflight and releases it after the run.
- `aghub install --apply` also holds `%ProgramData%\AgentsHub.install.lock` from before a cut first install's undo to the end of its run (first install or upgrade): the first-install journal has one fixed place, so a second apply blocks (exit 2) instead of undoing a live run; released in a `finally`.

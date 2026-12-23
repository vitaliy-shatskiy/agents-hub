# Golden files

The dry-run output of the install verbs in the PowerShell spelling of the options, and the registration and install log of an installed hub.
`aghub install` reads that registration and log and prints the same plan lines.
The structure, the row counts and the wording are the frozen ones; the values listed under Invented values are not.

## Machine state they describe

- Service `AgentsHub` installed and Running, delayed automatic start, account `.\aghub`, image `<DataDir>\bin\1a2b3c4d\AgentsHub.Core.exe` (build `1.0.0+1a2b3c4d`).
- `<DataDir>` = `C:\ProgramData\AgentsHub`; `bin\` holds `1a2b3c4d` (current) and `0f1e2d3c`; no swap journal, no commit mark, no install lock.
- Switches Graph, Memory, Search and Scheduling on; 17 memory roots, two with a repository and `Graph__GitPath`.
- Install log: 40 rows (16 Modify flip grants with `before`/`after`, 17 memory-root reads, 4 repository grants with `purpose`/`holder`, the eco folder's read, the owner's `bin\` read-execute, the agent usage directory).
- Every memory root already granted, so the upgrade dry run plans no grant; every flip grant still flipped, so the plain uninstall dry run is refused.
- The version to install is `5e6f7a8b`, the repository `<repo>`.

## Files

| File | What it holds |
|---|---|
| `live/environment.txt` | the service key's `Environment` value, one line per entry, in registry order |
| `live/service-key.txt` | the other values of the service key and its value names |
| `live/sc-qc.txt`, `live/sc-qfailure.txt`, `live/sc-qfailureflag.txt` | `sc.exe qc`, `qfailure` and `qfailureflag` of the service |
| `live/install-log.json` | `<DataDir>\install-log.json` |
| `live/bin-layout.txt` | `<DataDir>` and `<DataDir>\bin` with the link type and target of `current` |
| `dry-run/install-service.upgrade.txt` | the upgrade dry run, every value kept from the registration; exit 0 |
| `dry-run/uninstall-service.txt` | the uninstall dry run; exit 1, every flip grant still flipped |
| `dry-run/uninstall-service.keep-flip-grants.txt` | the uninstall dry run keeping the flip grants; exit 0 |

Dry-run files hold the whole output, LF line endings, one trailing newline.
`live/environment.txt` keeps the trailing space of `Embedding__QueryPrefix` and `Embedding__PassagePrefix`: it is part of the value.

## Invented values

One substitution runs through `live/`, `dry-run/` and the tests that quote them: change a value in all of them or in none.

- Build ids `0f1e2d3c`, `1a2b3c4d` and `5e6f7a8b` (oldest to newest).
- The backup directory, the model directory and their drive.
- The database size, the free space and the bytes needed; four times the database stays four times it.
- The log's `utc` values: one second apart in row order, with the number of fraction digits each row had.

## Placeholders

| Placeholder | Stands for |
|---|---|
| `<profile>` | the hub owner's profile directory |
| `<repo>` | the repository checkout |
| `<project-N>` | memory root N (`Memory__Roots__N`) |
| `<work-org>` | an organisation name |
| `<work-term-K>` | the K-th work term of the registration |
| `<owner-sid>`, `<account-sid>`, `<local-sid-RID>` | SIDs of the hub owner, of the hub account and of any other local account or group |
| `e<NNN>` | one name below a memory root, the same token everywhere; extensions and depth are kept |

Well-known SIDs and the AppContainer SID of `AgentsHub.Git` are written as they are.
Sizes and free space are masked in the comparison: a fake machine supplies its own.

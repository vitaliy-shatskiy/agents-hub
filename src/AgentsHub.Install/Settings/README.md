# Settings

The service's Environment lines (`NAME=value`, the hub's machine config) as the installer writes them.

| File | What |
|---|---|
| `HubLines` | the lines written on every run: Hub lines, hook journal, site lines, the optional eco and agent usage pairs, the git path |
| `SettingsMerge` | Hub lines, then one line per switch, then the config file's lines or the old unmanaged ones |
| `ConfigFile` | a JSON config file as `NAME__CHILD` / `NAME__<i>` lines; installer-owned keys refused |
| `ManagedKeys` | the table of keys the installer writes, with what writes them |
| `HubSwitches` | Graph, Memory, Search, Scheduling; which are on; the start rule (Memory needs Graph, Search and Scheduling need Memory) |
| `SettingLines` | a value by name, the memory roots in index order |

## Invariants

- Order of the merged lines: Hub lines (in `HubLines.Build` order), then the four switch lines in switch order, then the rest; the plan prints and the registry receives them in this order.
- A switch is on only when it was on or is enabled, and is not disabled: an upgrade alone never turns one on.
- A managed key never comes from a config file (refused) or from the old Environment (dropped), in the `__` or the `:` spelling: a new managed key is one row in `ManagedKeys.Table`.
- An optional section not configured (eco flag, agent usage, git) writes no line at all, never an empty value.
- Pure functions over strings: nothing here reads the machine; `ConfigFile.Convert` takes the file's text.

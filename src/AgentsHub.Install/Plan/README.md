# Plan

`InstallPlanner.Plan` plans one `aghub install` run without changing anything: the dry run prints it whole, the apply steps take the `InstallPlan` of a `Planned` outcome. The verb hands in `PlanInputs` (options, machine defaults, the source of the build, the installing user, `CommandNames`), the machine port and `PlanSeams`.

## Order (each step may end the run; nothing after it is read)

1. Switch names (`--enable`/`--disable`, a comma list split): an unknown name is blocked at once, exit 2.
2. Registered values as defaults (`OptionResolver`), each printed `kept from the existing service: ...`; a registered database outside a `...\data` directory, a refused version or a backup directory in or above the data fails, exit 1.
3. The config file's lines (`Settings/ConfigFile`), the installer's own lines (`HubLines`), the merge (`SettingsMerge`).
4. `IGrantPlanner.Refusal`: a refused eco flag, agent usage, hook journal or git option is blocked at once, exit 2.
5. No service: the first-install plan (`FirstInstallDryRun`); grants planned for the placeholder account, a blocked grant ends it before any step line.
6. A service: `UpgradePreflight` (swap state, account, versions, toolchain, service state and start mode, owner, database and free space, the CLI beside the service, switches, `GrantPreflight`), then the path conflicts and the lock holder. Every problem is collected; any blocked line ends the run, exit 2, after all of them are printed. A swap journal an earlier run left turns the collected lines into notes; the path conflict and the lock block a repair still.
7. Dry run only: `UpgradeDryRun` prints steps 2 to 7 (or the one line of a repair or an open).

## Seams

| Seam | Implemented by | What the plan takes from it |
|---|---|---|
| `IGrantPlanner` | `GrantPlannerAdapter` over `Grants/GrantPlanner` (drops the per-root blocked lines the preflight adds itself) | an option refusal; per root readable and refused, link lines; repository lines; agent usage readable; the rights lines; step 4's lines; blocked lines |
| `IRetentionPreview` | `RetentionPreview` over `Retention/BinRetention.DryRun` | the lines of its dry run, `current` read as the next version |
| `IPlanReads` | the verb (Windows) | `SwapJournal.Read` of the bin directory |

## Source

`SourceFacts` is what the build comes from, found by the verb: `CheckoutFacts` (built; needs dotnet and pnpm) or `PackageFacts` (a checked package, copied). Each holds its own lines of the plan; `ResolvedOptions.Package` carries the package to the publish step.

## Invariants

- Pure: every read goes through the port or a seam, nothing is written; the tests assert an empty write log.
- `CommandNames` spells every command and option the text names, so the golden files (`-Apply`, the PowerShell spelling) and the `aghub install` verbs (`--apply`) print from one code path.
- Exit codes are the outcome's: `Planned` 0, `Blocked` 2, `Failed` 1; nothing is thrown for an expected refusal.

# UpgradeFinish

The upgrade or switches-only run with `--apply` around `Upgrade/HubUpgrade`: the verb calls `UpgradeApply.RunAsync` with the planner's `InstallPlan`, the machine port and `UpgradeFinishSeams` (the upgrade's seams, the grant places, the data directory's close), once its install lock is taken. `UpgradeFinishSeams.Of` is what the verb passes: its close is the first install's own (`FirstInstall/DirectoryClose`, for the configured account), never a copy.

| File | What it does |
|---|---|
| `UpgradeApply` | the order below |
| `PreflightVerbProbe` | `AgentsHub.Core.exe preflight` with no copy on the installed image, 15 s: exit 2 with a `preflight: ` line, or the run is blocked; its directory's failed delete is a warning line, never the verdict (`VerbProbeResult`) |
| `StageStepsDecorator` | the upgrade steps with the stage kept; a switches-only run's publish names the installed image on the new settings, nothing built |
| `RecloseOnStartDecorator` | the service port with the reclose at the swap's start of the stage's private registration |
| `EmbeddingCheck` | one `aghub find hub --limit 1`, then up to 30 s every 500 ms for the Indexer worker of the new version |

## Order invariants

1. A switches-only run (mode `SwitchesOnly`: no journal to repair) probes the installed build first, before the repair check, the backup and anything else; a build without the verb ends the run with exit 2 and nothing changed but the probe's own `<DataDir>\preflight\<id>\`, removed after.
2. A switches-only run builds and publishes nothing: the swap's stage is the live image, with the same backup, preflight, swap and rollback as an upgrade.
3. The reclose (`--reclose-data-dir`, never in a switches-only run) runs inside the stopped window, after the private registration of the stage is written and before its start: the close first (its reset wipes every entry below `<DataDir>`), then the owner's `(OI)(CI)RX` on `bin` again through `OwnerBinGrant.Reclose`. A close that is refused, a grant plan that does not hold or a grant the guard refuses at its change throws at that start: the swap restores the previous version. It runs once per run.
4. Only after a verified upgrade (exit 0, not switches-only): `BinRetention.AfterUpgrade` keeps current and the version it replaced, then, with the switch Search on, the embedding check. Neither is ever a failure; the embedding check waits at most 30 s on the machine's clock.

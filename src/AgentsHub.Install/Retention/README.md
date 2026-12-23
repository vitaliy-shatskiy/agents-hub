# Retention

`BinRetention` clears superseded version directories under `bin\`, best effort: what it cannot remove is a line, never a failure. `AfterFirstInstall` keeps current and 2 other versions (`FirstInstallRetain`), `AfterUpgrade` current and its rollback (`UpgradeRetain`), run only after a verified upgrade; `PreviewUpgrade` / `DryRun` list the same before the swap, reading current as the stage.

## Order invariants

1. The plan first (`RetentionPlan.For` over `VersionDirectory.List`): the installed version and what current points to are neither counted nor removed; the kept full paths come first, then the newest by creation time; stamped siblings count with their version; leftovers always go.
2. Then the running programs: one started through `bin\current` skips everything (its version is unknown); a directory a program was started from is skipped. This check precedes the rename, because Windows renames a directory a program runs from.
3. Per directory: a link is never followed or deleted; each is renamed `<name>.old-<id>` before its tree delete; a refused rename means a file in it is open (skipped as in use); a failed delete leaves the `.old-` directory for a later run.
4. A dry run reads and lists only: no rename, no delete.

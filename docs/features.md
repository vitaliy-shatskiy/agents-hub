# Agents Hub - feature map

- What the product does for each kind of user, how a user reaches it, and what proves it works. Use the names here when talking about the product.
- The change that adds, renames or removes a feature updates its row in the same change. A row whose proof no longer exists is a finding.
- Proof paths: Playwright specs `web/apps/web/e2e/<file>` (`pnpm --dir web/apps/web e2e`), web unit tests `web/apps/web/src/<path>` (`pnpm --dir web test`), .NET tests `tests/<project>/<file>`. `no automated proof` = nothing found; check by hand.

## Web site: sign-in and shell

Landing page: `/` opens Tasks; a browser with no session goes to `/signin?next=<path>`.

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Enrol a passkey | `aghub site enroll` (elevated), open the printed link -> `/enroll` | `auth.spec.ts` "enrol, sign in, see the shell"; "used link says so" | used or expired link |
| Sign in with passkey | `/signin`, Sign in with passkey | `auth.spec.ts` "signed out shows sign-in only" | returns to `next` |
| Read-only agent session | `aghub site signin-link --minutes N`, open the link | `agent-link.spec.ts` | status bar marker, a write is refused with the reason, session ended |
| Session expired banner | session ends while editing | `auth.spec.ts` "session expired keeps the draft"; `card.spec.ts` "session expired keeps an open editor unsent" | draft kept |
| Sign out | account menu or Ctrl+K -> Sign out | no automated proof | hub down: toast, nothing changes |
| Tool stripe (left: Tasks, Facts, Graph, Atlas, Agents; gear = Settings) | left edge; Alt+1..Alt+5 | `shell.spec.ts` "only MVP navigation"; `src/shell/ToolStripe.test.tsx` | Agents only with a usage report |
| Back and Forward | Alt+Left / Alt+Right, mouse buttons 4/5 | `history.spec.ts` | tree and view restored |
| Command palette (places, theme, sign out, projects; search of tasks, facts and, on the Graph page, nodes) | Ctrl+K or the toolbar Search | `site-search.spec.ts` "Ctrl+K finds a task...", "Ctrl+K finds a fact..."; `src/shell/CommandPalette.test.tsx`, `paletteFound.test.tsx` | hover never selects (`shell.spec.ts`) |
| Project scope switcher and Org filter | toolbar, Pick the project scope | `src/shell/ProjectSwitcher.test.tsx` | capped project list |
| Theme menu (System, Light, Dark, Reset layout) | toolbar theme menu or Ctrl+K | `src/shell/ThemeMenu.test.tsx`; `shell.spec.ts` "both themes, both viewports" | |
| Status bar (backup, queued and rejected writes, Disconnected) | bottom bar | `shell.spec.ts` "quiet when healthy"; `src/shell/StatusBar.test.tsx` | no backup, backup overdue |
| Hub status popover (version, last verified backup, queued writes, workers) | click the hub item in the status bar | `src/shell/StatusBar.test.tsx` (not verified it opens the popover) | |
| Hub down banner | hub stops while the page is open | `shell.spec.ts` "hub down banner" | reconnect |
| Eco mode indicator | status bar, shown while eco is on | `src/shell/EcoItem.test.tsx` | countdown, open-ended |
| Waiting counter ("N waiting for you") | status bar | `waiting.spec.ts` "waiting count and answer" | 0, 1, many |
| Undo and redo with preview | Ctrl+Z / Ctrl+Shift+Z | `src/undo/undo.test.tsx`, `src/undo/undoKeys.test.ts` | refused step, kept changes |
| Toasts | after a write or a failure | `src/shell/toasts.test.ts` | |
| Layout fit (no sideways page scroll) | any place at 720-2560 px | `shell-fit.spec.ts`; `fit.spec.ts` | narrow viewport |

## Web site: Tasks (`/tasks`)

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Task list | Tasks | `tasks.spec.ts` "paging and footer" | empty, paged, footer counts |
| Live new rows | another client writes a task | `tasks.spec.ts` "new row pulses" | |
| Board view | Tasks -> View: Board, or B | `board.spec.ts` | drop rules, blocked task in progress |
| Board drag between columns | drag a card on the Board | `board.spec.ts` "drop rules" | refused drop |
| Tasks tree (left column) | Tasks, left column | `history.spec.ts` "Esc in the tree returns to the default list" | collapsed (`shell-fit.spec.ts`) |
| Filters (Project, Org, Status, Type, Priority, Size, Labels, Changed since, Changed by, Title contains) | toolbar Filter | `src/tasks/FilterBar.test.tsx`; `tasks.spec.ts` "the toolbar is one row..." | folded "Filters: n" |
| Group (None, Status, Project, Type) | toolbar Group | `menu-click.spec.ts` "the Tasks Group menu is a value picker" | |
| Columns: move, resize, hide, Reset columns | drag a header; Columns button | `drag-resize.spec.ts`; `fit.spec.ts`; `ui-narrow.spec.ts` "widening a column hides another" | kept after reload |
| Pane resize and Reset layout | drag a pane handle | `drag-resize.spec.ts` "every pane handle..." | |
| Row menu (Open, Copy id, Status, Priority, Close as duplicate, Drop) | right-click a row | `src/tasks/TaskList.test.tsx` | |
| Status and priority pickers | click the chip in a row or card | `pickers-one-click.spec.ts` | keyboard, press-and-release |
| Bulk bar (Set status, Set priority, Add/Remove label, Close as duplicate, Drop, Defer) | select several rows | `src/tasks/BulkBar.test.tsx`, `src/tasks/BulkBarLocked.test.tsx` | limit, refused ids |
| New task dialog | New task button or Alt+Insert | `src/tasks/dialogs/NewTaskDialog.test.tsx`; `site-search.spec.ts` "the Project view" | no title, no project |
| Inspector (Properties) | select a row; right stripe Inspector | `src/tasks/TasksScreen.test.tsx`; `tasks-columns.spec.ts` | 1280 px overlay (`card-history-narrow.spec.ts`), closed by Esc or its button (`narrow-window.spec.ts`) |
| Activity feed (Changes by: All, owner, Agents) | right stripe Activity | `src/tasks/ActivityFeed.test.tsx` | new pill, paged by 50 |
| Waiting island and Answer dialog (Answer keep open, Answer and close, Drop) | Waiting island in the left column | `waiting.spec.ts` | 600 px dialog fit |
| Task card (Details tab) | open a row (Enter or Open in a tab) -> `/tasks/<id>` | `card.spec.ts` | |
| Inline field edit with provenance | card, edit a field (E for title) | `card.spec.ts` "priority edit has site provenance" | Cyrillic layout |
| Edit conflict notice | two clients edit one field | `card.spec.ts` "concurrent title edit" | Review |
| Notes thread (Add a note) | card -> Notes | `src/tasks/card/TaskCard.test.tsx` | |
| Links panel and Add link dialog | card -> Links -> Add link | `src/tasks/card/TaskCard.test.tsx` | cycle refused, no match |
| Graph snippet | card, graph section | `snippet.spec.ts` | stays inside its section |
| History tab (Changed field, Author filters) | card -> History | `card-history-narrow.spec.ts` | narrow widths |
| As of (card) | card -> as of control | `card.spec.ts` "as-of" | did not exist yet, Back to now |
| Defer dialog | row menu or bulk bar -> Defer | `src/tasks/BulkBar.test.tsx` | date DD.MM.YYYY |
| Start blocked dialog | set a blocked task in progress | `board.spec.ts` "started blocked task sits in in progress" | |

## Web site: Facts (`/facts`)

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Facts list | Facts | `facts.spec.ts` "count = aghub fact list" | no sideways scroll |
| Memory cards tree | Facts, left column | `src/facts/FactTree.test.tsx` | |
| Facts filter (Retired hidden/shown) | toolbar filter | `src/facts/FactFilterBar.test.tsx` | |
| View: Facts / File | toolbar View | `memcard.spec.ts` "file view hash = disk hash" | no card picked |
| Hand-edited card warning | edit a card file on disk | `memcard.spec.ts` "a hand edit says file differs" | Import the file again |
| Fact inspector | select a fact | `tasks-columns.spec.ts` "the fact inspector"; `facts-verify-slow-read.spec.ts` | slow read; 1280 px overlay, closed by Esc or its button (`narrow-window.spec.ts`) |
| Mark verified | M, row menu or card | `facts.spec.ts` "mark verified"; `facts-verify-org.spec.ts` | fresh chip without reload |
| Run check | row menu -> Run check | `src/facts/card/FactCard.test.tsx` | |
| Fact card, history, as of | open a fact | `src/facts/card/FactCard.test.tsx`, `src/facts/card/FactAsOfHistory.test.tsx` | file-owned read-only (`facts.spec.ts`) |
| Stale source slot | a fact whose source changed | `src/facts/card/StaleSlot.test.tsx` | |
| Retire dialog | card -> Retire | `src/facts/card/FactCard.test.tsx` | no cards, failure |
| Supersede dialog | card -> Supersede | `src/facts/card/FactCard.test.tsx` | |
| Import review (Unresolved items, Similar pairs, Merge with passkey, Keep) | Facts tab Import review | `src/facts/ImportReview.test.tsx` | nothing imported, file gone |
| Directory switch (Import, Switch, Switch back with passkey) | Import review -> Switch directories | `directories.spec.ts`; `src/facts/dialogs/SwitchDialog.test.tsx` | cancelled, work before personal |

## Web site: Graph (`/graph`)

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Neighbourhood with Depth | Graph, pick a node, Depth | `graph.spec.ts` "counts at depth 1-3" | selection moves nothing |
| Path mode | Graph modes -> Path, choose the end | `graph.spec.ts` "path between two tasks"; `graph-layout.spec.ts` | no path |
| Impact mode | Graph modes -> Impact | `graph.spec.ts` "impact" | |
| Piles (grouped nodes) | many neighbours of one kind | `graph.spec.ts` "piles and no overlap" | opened pile at depth 2 |
| Graph as of | As of menu (1 h ago, Yesterday, A week ago, Date and time) | `graph.spec.ts` "as-of"; `src/graph/AsOfBar.test.tsx` | future refused, Back to now |
| Graph search | left column search | `src/graph/GraphSearch.test.tsx`; `graph.spec.ts` | collapsed island |
| Graph inspector | select a node | `src/graph/GraphInspector.test.tsx` | |
| Legend and minimap | toolbar | `fit.spec.ts` "shots for the report..." (screenshots only) | |

## Web site: Atlas (`/atlas`)

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Atlas home (eight view cards) | Atlas | `atlas.spec.ts` "the home shows the eight views as cards" | stale generation |
| Views: System landscape, Project, Dynamic, Deployment, Data model, Dependency matrix, Decisions map, Hook pipeline | home card or the views tree; G then a key | `atlas.spec.ts` "${view}: opens from its home card..."; "keyboard: G then a view" | empty: Nothing to draw |
| Project view drill-down (context to code, Backspace up) | Project view, open a module | `atlas.spec.ts` "an opened module is reached by clicks..." | no project, no containers (`atlas-short-window.spec.ts`) |
| Level of detail | control, + and -, Ctrl+wheel | `atlas.spec.ts` "the level of detail..." | |
| Filters | left column | `atlas.spec.ts` "filters toggle..." | all hidden |
| Matrix modes and Cycles chip | Dependency matrix | `atlas.spec.ts` "the matrix..."; "keyboard: the matrix" | no project to compare |
| Dynamic scenario picker, steps, Show more | Dynamic view | `atlas.spec.ts` "dynamic..."; `atlas-short-window.spec.ts` | no scenario |
| Atlas as of and What changed since | as-of menu | `atlas.spec.ts` "as-of..."; `menu-click.spec.ts` | nothing on that date |
| Overlays: Tasks, Commits heat | overlay chips | `atlas.spec.ts` "the overlay chips..."; "the Commits overlay..." | disabled in the past |
| Inspector and stacks | select a node | `atlas.spec.ts` "the inspector is an overlay at 1280 px"; "a stack..." | |
| Deep links | address with a selection | `atlas.spec.ts` "a deep link with a selection..."; "an unknown or stale selection..." | stale selection |
| Fit (F) and minimap | F; minimap toggle | `atlas-short-window.spec.ts` | 830 px |

## Web site: Agents and Settings

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Agents usage (runs by class, model and effort; failed runs and cost) | Agents | `agents.spec.ts`; `src/agents/AgentsScreen.test.tsx` | not configured (place hidden), no snapshot, unreadable snapshot, unknown model |
| Settings: Find a setting | gear or Ctrl+Alt+S | `shell-fit.spec.ts` "Settings: the gear shows the place..." | no match |
| Appearance: Theme | Settings -> Appearance | `settings.spec.ts` "tint"; "Appearance..."; `src/settings/AppearancePage.test.tsx` | |
| Passkeys: list, Add a passkey, Remove | Settings -> Passkeys (Alt Insert, Delete) | `settings.spec.ts` "passkeys"; `src/settings/PasskeysPage.test.tsx` | last passkey of a hostname refused |

## CLI (`aghub`)

Exit 0 ok, 1 refused, 2 could not run; `--json` for programs. Writes made while the hub is down are queued and replayed (`tests/AgentsHub.Cli.Tests/QueueTests.cs`).

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Ready tasks | `aghub ready` | `tests/AgentsHub.Cli.Tests/OutputTests.cs` (Ready_*) | truncated, complete |
| List tasks | `aghub list [--status ...]` | `tests/AgentsHub.EndToEnd.Tests/CliListTests.cs` | more line, decision = needs-owner |
| Show tasks | `aghub show <id...>` | `tests/AgentsHub.Cli.Tests/OutputTests.cs`; `tests/AgentsHub.EndToEnd.Tests/GrpcTests.cs` | mistyped option |
| Find tasks and facts | `aghub find <words>` | `tests/AgentsHub.Cli.Tests/FindVerbTests.cs` | |
| Fact pack for a brief | `aghub pack` | `tests/AgentsHub.Cli.Tests/HookSubagentTests.cs` (Pack_Verb_*) | bad class or budget |
| Task history | `aghub history <id>` | `tests/AgentsHub.EndToEnd.Tests/HistoryVerbTests.cs` | paged |
| Session capsule | `aghub capsule` | `tests/AgentsHub.EndToEnd.Tests/MemoryCoreTests.cs` (Capsule_*) | |
| Projects | `aghub projects` | `tests/AgentsHub.EndToEnd.Tests/GraphqlProjectProvenanceTests.cs` | |
| Add task | `aghub add --title ...` | `tests/AgentsHub.Cli.Tests/TaskAddVerbTests.cs`, `TaskAcceptanceVerbTests.cs` | dry run with --item |
| Update task | `aghub update <id> --rev <rev> ...` | `tests/AgentsHub.Cli.Tests/TaskAcceptanceVerbTests.cs` | stale rev |
| Note | `aghub note <id> --text ...` | `tests/AgentsHub.Cli.Tests/NoteAndReopenTests.cs` | |
| Claim and release | `aghub claim <id>`, `aghub release <id>` | `tests/AgentsHub.EndToEnd.Tests/CliTests.cs` (AddNoteClaimClose_ThroughTheExe); `tests/AgentsHub.Sessions.Tests/ClaimReleaseTests.cs` | |
| Close | `aghub close <id...> --outcome ...` | `tests/AgentsHub.Cli.Tests/ArgsTests.cs` (Close_*) | all or none, date not today |
| Reopen | `aghub reopen <id>` | `tests/AgentsHub.Cli.Tests/NoteAndReopenTests.cs` | not closed |
| Label | `aghub label <id> <label> [--remove]` | `tests/AgentsHub.Cli.Tests/ArgsTests.Refusals.cs` (Label_*) | needs-owner removal owner only |
| Link tasks | `aghub link ... [--remove]` | `tests/AgentsHub.EndToEnd.Tests/WriteReplyTests.cs` | cycle refused |
| Repair blocked flags | `aghub repair-blocked` | `tests/AgentsHub.Ubt.Tests/ReadinessPersistenceTests.cs` | |
| Register project and repository | `aghub project add`, `aghub repo add` | no automated proof (only the dry-run sweep `tests/AgentsHub.Cli.Tests/DryRunSweepTests.cs`) | |
| Import backlog | `aghub import backlog`, `aghub import verify` | `tests/AgentsHub.Cli.Tests/BacklogMapperTests.cs`; `tests/AgentsHub.Ubt.Tests/ImportSeqTests.cs` | conflict writes nothing |
| Backup | `aghub backup [--now]` | `tests/AgentsHub.EndToEnd.Tests/BackupTests.cs` | backups off: exit 2 |
| Facts | `aghub fact add / update / retire / show / list` | `tests/AgentsHub.Cli.Tests/FactVerbTests.cs` | |
| Fact backfill-checks (one-off) | `aghub fact backfill-checks` | `tests/AgentsHub.Cli.Tests/FactVerbTests.cs` | |
| Memory import, verify, report, merge | `aghub memory import / verify / report / merge` | `tests/AgentsHub.Cli.Tests/MemoryVerbTests.cs` | owner only for report, merge |
| Memory round trip | `aghub memory roundtrip` | `tests/AgentsHub.Cli.Tests/MemoryVerbTests.cs` | |
| Memory flip, unflip, flipped | `aghub memory flip / unflip / flipped` | `tests/AgentsHub.Cli.Tests/MemoryVerbTests.cs` | flipped exits 3 |
| Memory conflicts | `aghub memory conflicts` | `tests/AgentsHub.Cli.Tests/MemoryVerbTests.cs` | |
| Hub git check | `aghub memory git` | `tests/AgentsHub.Cli.Tests/MemoryGitVerbTests.cs` | |
| Graph link and show | `aghub graph link`, `aghub graph show` | `tests/AgentsHub.Cli.Tests/GraphVerbTests.cs` | |
| Atlas refresh | `aghub atlas refresh` | `tests/AgentsHub.Cli.Tests/AtlasVerbTests.cs` | |
| Atlas push | `aghub atlas push --config <file> [--write]` | `tests/AgentsHub.Cli.Tests/AtlasPushVerbTests.cs` | owner only |
| Atlas views and view | `aghub atlas views`, `aghub atlas view <name>` | `tests/AgentsHub.Cli.Tests/AtlasViewVerbTests.cs` | `view` needs Node.js 24 or later |
| Site enroll and signin-link | `aghub site enroll`, `aghub site signin-link` | `tests/AgentsHub.Cli.Tests/SiteVerbTests.cs`; `agent-link.spec.ts` | elevated owner only |
| Hook speed | `aghub perf [--days N]` | `tests/AgentsHub.Cli.Tests/PerfVerbTests.cs` | |
| Did-you-mean hints | a mistyped verb or option | `tests/AgentsHub.Cli.Tests/ArgsTests.cs` | |

## Installer (`aghub install`, elevated)

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| First install from the zip | `.\cli\aghub.exe install [--apply]` in the extracted folder | `tests/AgentsHub.Install.Tests/PackageInstallTests.cs`; `tests/AgentsHub.Cli.Tests/InstallRunTests.Package.cs` | damaged package, missing .NET runtime: exit 2 |
| First install from source | `dotnet run --project src/AgentsHub.Cli -- install [--apply]` in a checkout | `tests/AgentsHub.Install.Tests/FirstInstallTests.cs`, `PublishTests.cs` | a cut run is undone by the next one |
| Upgrade | the same command of the new zip or the pulled checkout | `tests/AgentsHub.Install.Tests/UpgradeTests.cs`, `SwapRepairTests.cs`; `tests/AgentsHub.Cli.Tests/VerbUpgradeStepsTests.cs` | a failure before the commit restores the old version |
| Settings and switches | `aghub install --config-file <file> --apply`, `--enable`, `--disable` | `tests/AgentsHub.Install.Tests/SettingsTests.cs`; `tests/AgentsHub.Cli.Tests/InstallRunTests.Package.cs` (Install_SettingsRunOfInstalledPackage_NeedsNoCheckout) | a hub built from source needs its checkout |
| `aghub` on the machine `Path` | first install; `--no-path` leaves it | `tests/AgentsHub.Install.Tests/MachinePathTests.cs` | a failed write is a warning |
| Restart | `aghub install restart` | `tests/AgentsHub.Install.Tests/RestartTests.cs` | acts at once |
| Uninstall | `aghub install uninstall [--apply]` | `tests/AgentsHub.Install.Tests/UninstallTests.cs` | the data stays without `--remove-data` |
| Package of a release | `aghub install package --version <v> --out <dir>` (not elevated) | `tests/AgentsHub.Install.Tests/PackageTests.cs` | a checkout with changes: exit 2 |

## Agent session (Claude Code hooks: `aghub-hook <event>`, wired by `deploy/hooks.settings.json`)

| Feature | How a user reaches it | What proves it works | Notes |
|---|---|---|---|
| Session capsule at start (goal line after compaction or resume) | SessionStart -> `aghub-hook session-start` | `tests/AgentsHub.EndToEnd.Tests/HookTests.cs`; `tests/AgentsHub.Cli.Tests/HookGoalTests.cs` | hub down: cached capsule marked stale |
| Prompt facts and placeholder lines | UserPromptSubmit -> `aghub-hook prompt` | `tests/AgentsHub.Cli.Tests/HookPushTests.Prompt.cs` | |
| Rule facts for a tool call | PreToolUse -> `aghub-hook pre-tool` | `tests/AgentsHub.Cli.Tests/HookPushTests.PreTool.cs` | context only, never a decision |
| File facts after Read/Edit/Write | PostToolUse -> `aghub-hook post-tool` | `tests/AgentsHub.Cli.Tests/HookPushTests.cs`; `tests/AgentsHub.EndToEnd.Tests/HookTests.Push.cs` | memory directory write reported |
| Subagent fact pack | SubagentStart -> `aghub-hook subagent-start` | `tests/AgentsHub.Cli.Tests/HookSubagentTests.cs` | |
| Session end releases claims | SessionEnd -> `aghub-hook end` | `tests/AgentsHub.Sessions.Tests/ClaimReleaseTests.cs` (End_*) | never-registered session |
| Hook time budget | every hook event | `tests/AgentsHub.Cli.Tests/HookBudgetTests.cs`, `HookExeDeadlineTests.cs` | hub slow or down |

## Other surfaces

- Hub API (gRPC over the named pipe, GraphQL for the site): not mapped; reached only through the site and `aghub`.
- Background jobs (scheduled backup, idle claim release, Atlas refresh): not mapped.
- MCP server: none found in the source.

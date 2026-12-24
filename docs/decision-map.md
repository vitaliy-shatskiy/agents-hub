# Decision map

Where each decision of [spec.md](spec.md) section 8 lives today.

`pwsh -File tools/decision-map/check-decision-map.ps1` checks the map: exit `0` all mapped, `1` something is missing or stale (one line each), `2` the check did not run. `-List` prints every decision with its key.

- **Key:** `D<n>`, the number of the decision.
- **Value:** `built: <file>` names a file that implements the decision, by its path from the repository root. `n/a: <reason>` says why there is none.
- **Note:** the opening words of the decision, then what is missing. The check does not read it.

| Key | Value | Note |
|---|---|---|
| D1 | built: README.md | The product is Agents Hub, and its first module is UBT. The name is ne... |
| D2 | n/a: met by this repository | The code lives in a repository of its own, agents-hub. |
| D3 | n/a: the logon start is superseded by D63 (service at boot) | The hub runs natively on Windows, not in Docker. Windows Task Schedule... |
| D4 | built: Directory.Build.props | The core runs on ASP.NET Core and .NET 11 with the normal JIT runtime.... |
| D5 | n/a: overtaken by the build - HotChocolate GraphQL (D111), no IEndpoint, no source generator | Code is split into modules and vertical slices, one class per endpoint... |
| D6 | built: src/AgentsHub.Core/Embedding/ProcessWorkerLauncher.cs | Heavy modules are separate processes from the start. The core wakes th... |
| D7 | n/a: not built: the hub reads only the journal of its own hooks | The program that runs a machine's other Claude Code hooks stays separa... |
| D8 | built: src/AgentsHub.Core/Graphql/HubSchema.cs | Inside, the transport is gRPC over named pipes. The site uses GraphQL... |
| D9 | n/a: superseded by D66 | The database is SQL Server LocalDB with temporal tables. |
| D10 | built: src/AgentsHub.Core/HubFeatures.cs | EF Core is the default data access, and Dapper is used where a measure... |
| D11 | n/a: superseded by D66 and D68 | Statistics live in a second LocalDB database without history. |
| D12 | n/a: superseded by D66 | The database sleeps when no agent session is live. |
| D13 | n/a: a machine upgrade outside the hub's code | SQL Server on a development machine is that machine's matter; the prod... |
| D14 | built: src/AgentsHub.Storage/HubBackup.cs | The database is backed up every day to another disk, with 14 copies an... - the encrypted copy is not built |
| D15 | built: src/Modules/AgentsHub.Scheduling/Domain/Job.cs | The scheduler is Quartz.NET with its store in SQL Server. - amended by D69 |
| D16 | built: src/AgentsHub.Cli/Verbs/Lists.cs | Agents work only through the CLI aghub and hooks. There is no MCP serv... |
| D17 | built: src/AgentsHub.Formats/Toon.cs | The data format for agents is TOON. |
| D18 | built: src/AgentsHub.Contracts/CapsuleLimits.cs | The start capsule holds up to 1,000 tokens: what changed, ready tasks,... - amended by D58 |
| D19 | built: src/AgentsHub.Cli/Queue/LocalQueue.cs | When the hub is unavailable, hooks do not block work and writes of the... |
| D20 | n/a: not built: approval of agent actions by risk | Risky actions of an agent need a confirmation by the owner, in the ses... |
| D21 | built: src/AgentsHub.Core/SiteHosting.cs | The sign-in to the site and every confirmation use a passkey or Window... |
| D22 | built: src/AgentsHub.Core/SiteOptions.cs | The site is reachable on localhost and, with a sign-in, over Tailscale... - Tailscale is not built |
| D23 | built: src/Modules/AgentsHub.Ubt/Domain/Project.cs | A task id is a counter per project with the project key, such as DEMO-... |
| D24 | built: src/Modules/AgentsHub.Ubt/Domain/TaskItem.cs | The types are Epic, Story, Task, Bug, Decision and Research, plus cust... |
| D25 | built: src/Modules/AgentsHub.Ubt/Domain/ItemStatus.cs | The statuses are open, in_progress, blocked (derived from links), wait... - blocked is derived, not a stored status |
| D26 | built: src/Modules/AgentsHub.Ubt/Domain/LinkTypes.cs | All link types of the Beads tracker are accepted. |
| D27 | built: src/Modules/AgentsHub.Ubt/IUbtService.cs | The hierarchy is organisation, project, repository. An organisation is... |
| D28 | built: src/Modules/AgentsHub.Ubt/Domain/Priority.cs | Priority is P0 to P4, size is XS to L, hours are optional. |
| D29 | built: src/AgentsHub.Hooks/CallerEnvelope.cs | Every change records the session, account, model, agent and tokens on... |
| D30 | built: src/Modules/AgentsHub.Ubt/Domain/DataClass.cs | Records of a work organisation are stored in full and only on this PC. |
| D31 | built: src/Modules/AgentsHub.Memory/Domain/DirectoryState.cs | The source of truth for memory is the database, and the markdown files... |
| D32 | built: src/AgentsHub.Core/Freshness.cs | An edit of a file reaches the database in two ways: a hook on Write an... |
| D33 | built: src/Modules/AgentsHub.Memory/Domain/Fact.cs | The unit of memory is one fact with a type, a validity period, a sourc... |
| D34 | built: src/AgentsHub.Cli/Verbs/ReadVerbs.cs | Hooks push facts on events, and aghub find searches by full text, vect... |
| D35 | built: src/Modules/AgentsHub.Graph/Domain/GraphNode.cs | The graph holds tasks, memory, rules, skills, agents, hooks, scripts,... |
| D36 | built: src/Modules/AgentsHub.Graph/Domain/EdgeKinds.cs | Parsers create the links of the graph, and an agent adds a link of mea... |
| D37 | built: src/AgentsHub.Core/Freshness.cs | A changed source marks a fact stale. The scheduler runs the checks a f... - the check by a local model is not built |
| D38 | n/a: not built: sync with GitHub Issues | GitHub Issues are synced both ways for the projects that switch it on,... |
| D39 | n/a: not built: pull and push of Azure DevOps items | Azure DevOps items are pulled on a schedule and pushed only on request... |
| D40 | n/a: not built: the hub lists sessions and does not control them | The hub sees agent sessions, writes to them, starts and stops them. |
| D41 | n/a: not built: the catalogue of actions | Actions come from a catalogue: a script, its parameters and a risk lev... |
| D42 | n/a: not built: notifications | Notifications go to Windows and a Telegram bot with buttons. |
| D43 | built: src/Modules/AgentsHub.Memory/Cards/CardDocument.cs | Everything is imported, closed items included. A local model cuts the... - the local model is not built |
| D44 | built: src/AgentsHub.Core/Graphql/ProjectMutations.cs | Projects are found on their own, and the owner confirms them. |
| D45 | built: src/AgentsHub.Cli/Verbs/Invocation.cs | The CLI accepts the commands of the earlier file-based backlog tool. |
| D46 | built: web/package.json | The front end is a pnpm monorepo with packages/core and apps/web: Reac... - amended by D102 |
| D47 | n/a: not built: OpenTelemetry, log files and a log page; ILogger writes to the Windows event log | Logs use ILogger and OpenTelemetry, go to files and a statistics store... |
| D48 | built: src/Modules/AgentsHub.Atlas/AtlasRefreshJob.cs | Diagrams are generated from real data and refresh themselves. A drawin... |
| D49 | built: src/AgentsHub.Install/Upgrade/HubUpgrade.cs | A deployment follows green tests and a review, and rolls back on its o... |
| D50 | n/a: the scope of the first release, nothing to build | The first release was the task core, CLI and import, capsule and hooks... |
| D51 | n/a: order of work, nothing to build | A part of the product goes through specification, architecture, review... |
| D52 | built: src/AgentsHub.Core/HubGrpcService.cs | Agents file tasks themselves, with a discovered-from link, a by-agent... |
| D53 | built: src/AgentsHub.Storage/ChangeLogInterceptor.cs | The history of tasks and facts is kept forever. Raw statistics are kep... |
| D54 | n/a: how the hub came into use, nothing to build | In a project that uses it, the hub takes the place of an earlier task t... |
| D55 | built: src/AgentsHub.Core/MemoryConfig.cs | The code is written to be published. Paths, names, projects and the ru... |
| D56 | built: web/apps/web/playwright.config.ts | The site supports 2560x1440, 1920x1080 and one phone, with a layout fo... - desktop sizes; the phone layout is not built |
| D57 | n/a: a process step outside this repository; its result is web/design-system | The visual design is made in a design tool, from one description of th... |
| D58 | built: src/AgentsHub.Contracts/CapsuleLimits.cs | The cap of the capsule is counted in characters, not tokens. It starte... |
| D59 | built: src/Modules/AgentsHub.Sessions/SessionService.cs | A task created while the hub is down gets a placeholder <KEY>-?<6 char... |
| D60 | built: src/AgentsHub.Core/SiteHosting.Auth.cs | There are two passkey registrations, one for localhost and one for the... - localhost only; Tailscale is not built |
| D61 | n/a: not built: the encrypted export | The encrypted export uses age. |
| D62 | built: src/Modules/AgentsHub.Memory/BackFlow/Generator.cs | Only memory files are generated. Rules, CLAUDE.md, skills and agents s... |
| D63 | built: src/AgentsHub.Install/FirstInstall/AccountSteps.cs | The trust boundary is a Windows identity. The core is a service under... - the service identity; approvals (D20) are not built |
| D64 | n/a: build order of the MVP, nothing to build | The build order is tasks with CLI, import and hooks; then memory, grap... |
| D65 | built: src/AgentsHub.Core/CallerIdentity.cs | Elevated sessions are trusted. An administrator can take over any file... |
| D66 | built: src/AgentsHub.Storage/HubDb.cs | The store is SQLite: one file opened in the core, one writer, a change... |
| D67 | built: src/AgentsHub.Storage/ChangeLogInterceptor.cs | History is one change log, log_Change, with the row after each change,... |
| D68 | n/a: not built: the statistics store | Statistics are daily JSONL files with aggregates in DuckDB, so the mai... |
| D69 | built: src/Modules/AgentsHub.Scheduling/Domain/Job.cs | The scheduler is Quartz.NET with its in-memory store and a sched_Job t... |
| D70 | built: src/Modules/AgentsHub.Search/Embeddings/Embeddings.cs | Vector search is exact, over an int8 copy in a memory-mapped file, wit... |
| D71 | built: src/AgentsHub.Storage/HubDb.cs | SQLite runs with synchronous=FULL, so a confirmed write survives a pow... |
| D72 | built: src/AgentsHub.Contracts/Security/ITransportSecurity.cs | Parts that exist only on Windows get a thin interface when another sys... - only the transport security has an interface |
| D73 | built: README.md | The first slice is tasks, CLI, import, capsule and hooks. |
| D74 | built: src/AgentsHub.Cli/Verbs/ImportVerbs.cs | The first slice imports every row of the old backlog, closed ones incl... |
| D75 | built: src/AgentsHub.Cli/Import/BacklogMapper.cs | An imported row with the status decision becomes a task of type Decisi... |
| D76 | built: src/AgentsHub.Cli/Verbs/ImportVerbs.cs | A backlog moves to the hub in one step: import, a check row by row, an... |
| D77 | built: src/AgentsHub.Cli/Import/BacklogMapper.cs | An imported row keeps its old number in the external id. |
| D78 | built: src/AgentsHub.Install/FirstInstall/AccountSteps.cs | The Windows service and the hub account come last in the first slice.... |
| D79 | n/a: no encryption at rest, nothing to build | The database is not encrypted at rest. Its access list protects it, an... |
| D80 | built: src/AgentsHub.Cli/Output.cs | aghub prints TOON by default and JSON with --json. There is no output... |
| D81 | built: src/AgentsHub.Cli/Aghub.cs | The first verbs are ready, list, show, add, note, claim, close, link,... |
| D82 | built: src/Modules/AgentsHub.Memory/MemoryService.Changes.cs | The capsule holds, in this order: changed, mine, ready (five at most),... |
| D83 | built: src/Modules/AgentsHub.Sessions/SessionService.cs | The project of a session comes from its directory. An unknown director... |
| D84 | built: src/Modules/AgentsHub.Atlas/AtlasSources.cs | The maps are generated from real data and never drawn by hand: one of... |
| D85 | built: src/Modules/AgentsHub.Atlas/AtlasViews.cs | More kinds of maps are generated: the C4 levels of a project, scenario... |
| D86 | built: src/AgentsHub.Core/AtlasRegistrations.cs | The maps are a module of their own, the Atlas. It owns no second copy... |
| D87 | built: src/AgentsHub.Install/Upgrade/CurrentLink.cs | The CLI on PATH is the copy beside the service, which only administrat... |
| D88 | n/a: no export back to the old file, nothing to build | A backlog import is rolled back only until the first real write to the... |
| D89 | n/a: a process step outside this repository | The move of an existing backlog runs in a session of its own, with oth... |
| D90 | n/a: order of work, nothing to build | Memory and graph build on the tasks, and the site builds on all three. |
| D91 | built: src/Modules/AgentsHub.Memory/Cards/CardDocument.cs | Code cuts a card into facts: a list item or a paragraph is one fact, a... - the code cut; the split by a model is not built |
| D92 | built: src/AgentsHub.Cli/Verbs/MemoryVerbs.cs | The database becomes the source of truth of a memory directory only af... |
| D93 | built: src/Modules/AgentsHub.Memory/Cards/CardRenderer.cs | A generated memory file keeps the shape of the card: the same path, na... |
| D94 | built: src/Modules/AgentsHub.Graph/Domain/GraphNode.cs | Cards in an archive are imported as closed facts. Links to a card that... |
| D95 | built: src/AgentsHub.Core/Freshness.cs | A fact turns stale when the hash of a file, commit or card it cites ch... |
| D96 | built: src/AgentsHub.Cli/Verbs/MemoryVerbs.cs | Facts that are equal after normalisation merge into one, shown in ever... |
| D97 | built: src/AgentsHub.Contracts/Protos/hub.proto | Vectors come from a small local model on the CPU, and no record leaves... |
| D98 | built: src/Modules/AgentsHub.Memory/Domain/PushedFact.cs | A hook adds a few facts when an agent touches a linked file or task, a... |
| D99 | built: src/Modules/AgentsHub.Memory/Domain/FactType.cs | A fact inherits the type of its card (user, feedback, project, referen... |
| D100 | built: src/AgentsHub.Install/Grants/LinkSearch.cs | A card reached through several directory links is imported once, by it... |
| D101 | built: web/apps/web/src/routes.tsx | The first site is for desktop windows of 720 px and up: tasks as a lis... - phone layouts are not built |
| D102 | built: web/apps/web/build/plugins.ts | The site takes behaviour and accessibility from React Aria Components... |
| D103 | built: web/packages/core/src/layout/types.ts | The graph and the Atlas use one layout engine written for the hub. It... |
| D104 | built: src/AgentsHub.Core/Graphql/TaskMutations.cs | The site can write everything it shows: tasks, facts and memory direct... |
| D105 | built: src/AgentsHub.Core/ChangeFeed.cs | The site updates live through GraphQL subscriptions fed by the change... |
| D106 | built: src/AgentsHub.Core/MemoryGrpcService.cs | The site needs a passkey from its first day. The first registration an... |
| D107 | built: web/apps/web/src/shell/EcoItem.tsx | The site shows the power mode of the machine and does not switch it. - switching modes on the site is not built |
| D108 | built: src/AgentsHub.Core/Graphql/SiteScopes.cs | Four details of the design are settled: a selected row is shown by its... |
| D109 | n/a: the design export commit, nothing to build | An export of the design is committed on its own, unchanged, and the co... |
| D110 | built: src/AgentsHub.Install/Settings/HubLines.cs | The core serves the site itself, over HTTP on 127.0.0.1 only, with Gra... - TLS and Tailscale are not built |
| D111 | built: src/AgentsHub.Core/Graphql/HubSchema.cs | The GraphQL layer calls the services of the modules and reads no table... |
| D112 | built: src/AgentsHub.Core/Graphql/DirectoryMutations.cs | Switching a memory directory, and switching it back, needs a fresh pas... |
| D113 | built: web/packages/core/src/i18n/en.ts | The front end uses pnpm in a pinned version, React 19, Vite, the Relay... |
| D114 | built: web/apps/web/src/shell/theme.ts | The site follows the theme of the system by default and offers System,... |
| D115 | built: web/apps/web/playwright.config.ts | Vitest tests the shared code and the components, and Playwright runs t... |
| D116 | n/a: order of work, nothing to build | The site is built in five parts, each accepted on a running hub before... |
| D117 | built: web/apps/web/src/routes.tsx | A place that is not built yet is hidden from the navigation. |
| D118 | built: src/AgentsHub.Core/Graphql/PasskeyMutations.cs | Removing a passkey needs a fresh confirmation with a passkey. |
| D119 | built: src/AgentsHub.Core/Graphql/PasskeyNode.cs | The last passkey cannot be removed on the site. The page names aghub s... |
| D120 | built: web/apps/web/src/auth/SessionExpiredBanner.tsx | After a session expired and the user signs in again, only edits that w... |
| D121 | built: src/AgentsHub.Core/Graphql/ChangeSubscription.cs | The "Signed out" banner appears as soon as any answer of the hub says... |
| D122 | built: src/AgentsHub.Core/SiteHosting.cs | After the sign-in the site returns to the page that asked for it, and... |
| D123 | built: src/AgentsHub.Core/SiteHosting.Links.cs | An enrolment link that expires while Windows Hello is open is expired.... |
| D124 | built: web/apps/web/src/shell/EcoItem.tsx | Several power modes at once are shown as one item each. More than two... - the hub reports one mode so far, eco |
| D125 | n/a: not built: renaming a passkey | The name of a passkey comes from the device. Renaming comes later. |
| D126 | built: src/AgentsHub.Core/OwnerRule.cs | Switching a directory from the site needs a fresh passkey confirmation... |
| D127 | built: src/AgentsHub.Install/Grants/EcoFolderGrant.cs | The site reads the power state from a folder made for that file. The h... |
| D128 | n/a: an accepted risk, nothing to build | An accepted risk: browsers send a cookie to every port of localhost, s... |
| D129 | built: src/AgentsHub.Core/SiteHosting.Auth.cs | Adding a passkey needs a confirmation with an existing one first, so t... |
| D130 | built: src/AgentsHub.Core/ColourSlotStart.cs | Projects get one of eight colours in the order of their ids, and the c... |
| D131 | built: src/AgentsHub.Core/Graphql/ProjectMutations.cs | A project an agent created has no colour until it is confirmed. |
| D132 | built: web/apps/web/src/tasks/live.ts | The pulse of a changed row is part of the design system. The site draw... |
| D133 | built: web/apps/web/src/tasks/card/CardHeader.tsx | A task that waits for the owner shows the first paragraph of its descr... |
| D134 | built: web/packages/core/src/tasks/filter.ts | The status filter of the site uses the status shown, so blocked tasks... |
| D135 | built: web/packages/core/src/tasks/filter.ts | Tasks opens with live tasks, the last changed first, in the project of... |
| D136 | built: web/packages/core/src/tasks/live.ts | A row that stops matching the filter after a live change stays in plac... |
| D137 | built: src/AgentsHub.Core/HubGrpcService.cs | aghub history <id> prints the changes of a task with their provenance,... |
| D138 | built: web/packages/core/src/tasks/moves.ts | The board refuses some moves: nothing is dropped into blocked, and a b... |
| D139 | n/a: a limit of the inspector, nothing to build | The task inspector does not show candidates for duplicates. |
| D140 | n/a: an acceptance step, nothing to build | The acceptance of the Tasks part includes the passkey settings and the... |
| D141 | built: web/packages/core/src/tasks/moves.ts | A blocked task that was started is in the board's "in progress" column... |
| D142 | n/a: not built: grouping by parent epic | The task list is not grouped by parent epic, because such groups do no... |
| D143 | built: src/AgentsHub.Core/Graphql/MemoryTypes.cs | "Needs check" counts only facts whose check failed, is stale or never... |
| D144 | built: src/AgentsHub.Core/Graphql/MemoryInputs.cs | "All projects" in Facts opens the personal memory. Each work organisat... |
| D145 | built: src/Modules/AgentsHub.Graph/Indexing/DiffRanking.cs | A stale fact shows what changed in its source: the commits since the f... |
| D146 | built: src/AgentsHub.Core/Graphql/SwitchStep.cs | A directory switch shows four steps: compare every byte, keep the orig... |
| D147 | built: web/apps/web/src/facts/DirectorySwitch.tsx | A switch that was interrupted shows the state of the database, and the... |
| D148 | built: src/AgentsHub.Core/Graphql/MemoryQueries.cs | With memory switched off, Facts shows one empty page that names the se... |
| D149 | built: src/AgentsHub.Core/Graphql/FactMutations.cs | A conflict offers only the answers that are possible: keep the edit of... |
| D150 | built: src/AgentsHub.Core/Graphql/FactMutations.cs | Superseding a fact and editing it are one write. |
| D151 | built: src/AgentsHub.Core/Graphql/DirectoryComparisons.cs | Directory comparisons run one at a time and are kept until the memory... |
| D152 | n/a: an acceptance step, nothing to build | The acceptance of the switch page compares it with aghub memory flippe... |
| D153 | built: src/AgentsHub.Core/MemoryConfig.cs | Links between tasks are mirrored in the graph. A link between a person... |
| D154 | built: src/AgentsHub.Core/Graphql/GraphQueries.cs | The graph can be shown as of a past instant, and the Atlas uses the sa... |
| D155 | n/a: not built: saved graph views, the activity panel, the missing-target actions | Saved graph views, an activity panel in the graph, and actions on a mi... |
| D156 | n/a: an acceptance step, nothing to build | The acceptance of the graph includes the small graph on the task card. |
| D157 | built: web/packages/core/src/graph/vocab.ts | The graph shows 16 kinds of nodes plus "missing target", and 7 kinds o... |
| D158 | built: src/AgentsHub.Core/Graphql/GraphQueries.cs | The path mode draws up to three paths of at most six steps that share... |
| D159 | built: web/apps/web/src/graph/GraphCanvas.tsx | The graph has three levels of detail, Far, Middle and Near, and no per... |
| D160 | built: web/packages/core/src/graph/view.ts | The graph draws at most 200 single edges, the strongest first, and say... |
| D161 | built: src/AgentsHub.Core/GraphScopes.cs | "All projects" in the graph shows the personal organisations only. |
| D162 | built: src/AgentsHub.Core/Graphql/GraphQueries.cs | The walk, the paths and the search of the graph are capped and say so.... |
| D163 | built: web/packages/core/src/layout/order.ts | The order inside a column of the graph and the plus and minus keys fol... |
| D164 | n/a: an acceptance step, nothing to build | The acceptance of the graph includes the view as of a past instant. |
| D165 | built: src/Modules/AgentsHub.Graph/AttrJson.cs | What a node carries beyond its kind, key and label is kept per source... |
| D166 | built: src/Modules/AgentsHub.Graph/Domain/GraphEdge.cs | An edge keeps the line it was read from. An edge that only moved to an... |
| D167 | built: src/AgentsHub.Core/Graphql/SiteAtlasGeneration.cs | The server returns the nodes and edges of a view. Groups, levels, layo... |
| D168 | built: src/Modules/AgentsHub.Atlas/AtlasViews.cs | The views of the Atlas are constants in code. There are no saved views... |
| D169 | built: src/AgentsHub.Cli/Verbs/AtlasVerbs.cs | A node whose file changed after the last push is marked "source change... |
| D170 | built: src/AgentsHub.Contracts/Protos/hub.proto | The as-of arrows of the Atlas step from push to push. |
| D171 | built: src/AgentsHub.Core/Graphql/AtlasQueries.cs | The task overlay counts the tasks that are linked to files in a contai... |
| D172 | n/a: not built: the overlay of live sessions | An overlay of live sessions comes later. |
| D173 | built: src/Modules/AgentsHub.Graph/Parsing/Project/DecisionCitationsParser.cs | On the map of decisions, one that was superseded or replaced is struck... |
| D174 | built: src/Modules/AgentsHub.Atlas/Probe/DeployProbe.cs | The check of the live deployment runs in the owner's aghub atlas push,... |
| D175 | built: src/Modules/AgentsHub.Atlas/Overlay/CommitCounts.cs | The Atlas has overlays for commits and tasks. Overlays for tests and l... - overlays for tests and lines of code are not built |
| D176 | built: src/Modules/AgentsHub.Atlas/AtlasViews.cs | The Atlas has the eight views of D101. The separate generator it grew... |
| D177 | built: src/Modules/AgentsHub.Atlas/AtlasService.Views.cs | A module whose feature is switched off is marked as planned in the dat... |
| D178 | built: src/AgentsHub.Core/GraphScopes.cs | "All projects" in the Atlas shows the personal organisations only. A c... |
| D179 | n/a: an acceptance step, nothing to build | Every Atlas canvas must pass the layout check at both desktop sizes, a... |
| D180 | built: src/AgentsHub.Core/Graphql/SiteAtlasHome.cs | A card on the Atlas home counts the same units as the totals inside it... |
| D181 | built: src/Modules/AgentsHub.Graph/Indexing/Indexer.cs | A hub that refreshes the Atlas itself writes the same data as the owne... |
| D182 | built: src/AgentsHub.Core/Graphql/AtlasQueries.cs | The activity list of the Atlas inspector shows pushes only. |
| D183 | built: src/AgentsHub.Install/Grants/OwnerBinGrant.cs | The installer gives the owner's user read and execute on the binaries,... |
| D184 | built: src/AgentsHub.Core/Graphql/ProjectMutations.cs | The owner confirms a project an agent created on the Tasks page. It th... |
| D185 | built: web/apps/web/src/settings/AddPasskeyDialog.tsx | The first step of adding a passkey is valid for two minutes and once.... |
| D186 | built: src/AgentsHub.Core/Freshness.cs | The setting that D148 names is Memory:Enabled. |
| D187 | built: src/Modules/AgentsHub.Graph/Indexing/FactTerms.cs | A word of a fact counts for the order in D145 when it is an identifier... |
| D188 | built: web/apps/web/src/tasks/live.ts | At most ten rows pulse per second; the others show only a stripe at th... |
| D189 | built: web/apps/web/src/tasks/TaskList.tsx | A new row that arrives while the list is scrolled waits behind the "N... |
| D190 | built: web/packages/core/src/atlas/views.ts | The newer kinds of nodes have their own colours and icons. A C4 node i... |

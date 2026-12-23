# Agents Hub - product specification

What the hub does and why. How it is built is in [architecture.md](architecture.md), how to run it in [operations.md](operations.md), and the list of features with their tests in [features.md](features.md).

Sections 1 to 6 describe the product as it is, and section 7 what is planned. Section 8 lists every decision with its number. Code, tests and commits cite the section and decision numbers, so neither is ever renumbered.

## 1. Purpose

One service on one Windows PC gives its owner and the owner's coding agents a shared source of truth for work and knowledge:

- **Tasks** (UBT, the Unified Backlog Tracker): every task of every project, with its full history.
- **Memory as facts**: short, dated facts with a source, instead of long notes nobody can check.
- **Graph**: links between tasks, facts, files, commits, rules, hooks and code, with a mark on every fact whose source changed.
- **Atlas**: generated maps of each project and of the agent setup of the machine.

Two limits shape the design. The hub must not be felt on the PC, and an agent must spend few tokens on it.

## 2. Users and surfaces

| User | Surface |
|---|---|
| The owner: the Windows user who installed the hub | the web site on `localhost`, signed in with a passkey; `aghub` in a terminal |
| Coding agents: Claude Code sessions and their subagents, or any program that can run a command | `aghub`, and hooks for Claude Code |

There is no MCP server and no access from another machine.

## 3. Scope

**In the product:** the four parts of section 1, the CLI, the session capsule, the Claude Code hooks, search, the web site for desktop screens, scheduled checks, backups and an installer.

**Not in the product by choice:** Docker, more than one user, replication between machines, and files stored in the project repositories.

**Planned, not built:** see section 7.

## 4. Functional requirements

### 4.1 UBT

- **Hierarchy:** organisation, project, repository. An organisation is *work* or *personal*, and its records carry that class.
- **Ids:** the project key and a counter, such as `DEMO-12`. The number of an outside tracker is a separate field.
- **Fields:** type, title, status, priority P0 to P4, size XS to L, hours, description, design, acceptance, a date to defer to, a due date, labels, notes that are only added to.
- **Statuses:** open, in_progress, waiting, deferred, watch, done, dropped. *Blocked* is not set by hand. The hub derives it from links and keeps it up to date.
- **Links:** `blocks`, `conditional-blocks`, `waits-for` and `parent-child` affect readiness. Any other name in lower case is a link that only informs.
- **Ready list:** open tasks nothing blocks, by priority.
- **Claims:** an agent claims a task before it works on it. The claim is released when the session ends or was idle for 24 hours.
- **Tasks filed by agents** get the label `by-agent` and, when the agent works on another task, a `discovered-from` link to it. A new task close to a live one is refused with the name of that one.
- **History:** every change is kept with the session, account, model and agent that made it. A task can be shown as it was at any past instant.

### 4.2 Agent interface

- `aghub` is the only way in for agents. Every command prints TOON, or JSON with `--json`. Output is bounded, says what it left out and names the next command.
- **Capsule:** at the start of a session and after a compaction, a summary of at most 3,000 characters: standing facts, what changed since the last session, the session's own tasks, the ready tasks, worktrees. Code builds it; no model is called.
- **Facts on events:** hooks add facts that belong to the file, task or prompt at hand. The amount per call is capped, and a session gets a fact once.
- **Search:** `aghub find` combines full text, meaning and links.
- **Hub down:** hooks return at once and never block the agent. Writes wait in a local queue and are replayed in order when the hub is back. Reads say that the hub is unavailable.

### 4.3 Memory and facts

- A fact is one to three lines with a type (user, feedback, project, reference), a source, a validity period and its successor when it was replaced.
- Memory directories hold markdown cards. The hub reads them, cuts them into facts and follows every later edit.
- A directory can be handed over to the hub (a *flip*). Its card files are then generated from the facts, and edits of the files still flow back. The file wins when both changed.
- **Freshness:** when a file, commit or card a fact cites changes, the fact is marked stale and shown with `check:`. A fact can carry a registered check, which the scheduler runs. An agent can only name a check from the list; it cannot supply a command.
- Facts with the same text are merged. Facts with a similar meaning are listed for review, never merged on their own.

### 4.4 Graph

- Nodes are tasks, facts, cards, files, commits, projects, repositories, hooks, skills, agents, rules, scripts, settings, documents, decisions and parts of the code.
- Parsers make the links from the files themselves. One command adds a link by hand.
- The site shows the neighbourhood of a node, the paths between two nodes, and what a change of a node touches. Each can be shown as of a past instant.
- The Atlas draws eight views from the same links: system landscape, project, dynamic, deployment, data model, dependency matrix, decisions and hook pipeline.

### 4.5 Sync

Not built. The hub does not exchange tasks with GitHub or Azure DevOps. The external number of a task is a plain field.

### 4.6 Control

Not built. The hub does not start, stop or message agent sessions, runs no scripts on request and sends no notifications.

### 4.7 Security and data classes

- The hub runs under its own Windows account. Agents reach the data only through its pipe.
- Actions only the owner may take need an elevated terminal, or the signed-in site. The most sensitive ones ask for the passkey again.
- The site is reachable on `localhost` only.
- The records of a work organisation are shown only in its own projects. The hub sends no record off the machine.

### 4.8 Operations

- The core is a Windows service under its own account and starts at boot. Its jobs run in its own scheduler.
- **Read rights of the hub account.** The account needs to list and read every configured memory root, every repository whose files the facts cite, and the power-state file. The installer grants them. Without a right the cited source is "unknown", which never makes a fact stale, and an unreadable power state counts as a pause of the embedding.
- **Write right of a flip.** The account needs Modify on the flipped directory and on the real directory of each card it shows, and on nothing else. `aghub install flip-grant` gives it for one directory. A card is written to a temporary file `.<name>.<guid>.aghub-tmp` beside it, which then replaces it. The replaced content is kept until it was compared with what the hub expected, so an edit that landed in between is put back. Temporary files older than 10 minutes are deleted. `aghub memory flip` first tests exactly these rights and refuses, with the name of the directory or file, when one is missing. An unflip needs no right and changes no file.
- A verified backup is made every day and restored as a test every week.
- An upgrade that fails puts back the previous version and its database.

### 4.9 Site layout

- The site supports windows from 720 px wide. It is checked at 2560x1440 and 1920x1080.
- Its look comes from the design system in `web/design-system`. It follows the light or dark theme of Windows unless one is chosen.
- Dates are `DD.MM.YYYY` and times use 24 hours. The interface is in English.

## 5. Non-functional requirements

| Area | Requirement | How it is checked |
|---|---|---|
| Memory | an idle core stays under 400 MB working set and 250 MB private bytes; this is an alarm, not a limit | by hand |
| Hook time | a hook has a hard budget and then gives up; an agent never waits for a slow hub longer than that | hook budget tests |
| Tokens | capsule of at most 3,000 characters; the facts of one hook call are capped | unit tests |
| Availability | a hub that is down never blocks an agent | tests that stop the core |
| Durability | no lost update with several writers at once | concurrency tests |
| Publishable code | no owner's paths, names or projects in code; they are settings and data | the release check scans every file |

## 6. Existing backlogs and memory

- `aghub import backlog` reads a `backlog.jsonl` file, closed rows included, and `aghub import verify` compares every field afterwards. Nothing is deleted.
- `aghub memory import` reads memory directories without changing a file.

## 7. Planned

None of this is built, and there are no dates.

- Two-way sync with GitHub Issues, and pull of Azure DevOps items
- Messages to agent sessions, and starting and stopping them
- A catalogue of actions with approval by risk
- Notifications in Windows and Telegram
- Access from a phone over Tailscale, with a layout for it
- Usage statistics kept in a store of their own
- An encrypted backup of the personal records outside the PC

## 8. Decisions

One numbered item per decision. A later decision can supersede or amend an earlier one; both then stay. "Not built" marks what the product does not have today. [decision-map.md](decision-map.md) says where each one lives in the code.

**Platform**

1. The product is Agents Hub, and its first module is UBT. The name is neutral, because agents of any vendor use the same CLI.
2. The code lives in a repository of its own, `agents-hub`.
3. The hub runs natively on Windows, not in Docker. Windows Task Scheduler starts it at logon. *(Superseded by D63: a Windows service starts at boot.)*
4. The core runs on ASP.NET Core and .NET 11 with the normal JIT runtime. .NET 11 is a standard-term release (STS), not LTS: Microsoft supports it until 14 November 2028. NativeAOT is used only where a measurement shows the need; today that is the hook program.
5. Code is split into modules and vertical slices, one class per endpoint. *(Amended by D111: the API of the site is a GraphQL schema, and the few HTTP routes are minimal APIs.)*
6. Heavy modules are separate processes from the start. The core wakes them on request and stops them after 10 idle minutes. The reason is memory.
7. The program that runs a machine's other Claude Code hooks stays separate from the hub, and the hub reads its statistics. *(Not built; the hub reads only the journal of its own hooks.)*
8. Inside, the transport is gRPC over named pipes. The site uses GraphQL on HotChocolate with projections, data loaders and subscriptions.

**Data**

9. The database is SQL Server LocalDB with temporal tables. *(Superseded by D66: SQLite.)*
10. EF Core is the default data access, and Dapper is used where a measured speed need calls for it. *(Amended by D66: the EF Core SQLite provider, a `Revision` token, history in a change log.)*
11. Statistics live in a second LocalDB database without history. *(Superseded by D66: statistics stay out of the main database.)*
12. The database sleeps when no agent session is live. *(Superseded by D66: there is no database process to sleep.)*
13. SQL Server on a development machine is that machine's matter; the product uses SQLite.
14. The database is backed up every day to another disk, with 14 copies and a weekly restore test. An encrypted copy of the personal records goes to a private repository. *(The encrypted copy is not built.)*
15. The scheduler is Quartz.NET with its store in SQL Server. *(Amended by D66: the store is in memory, and the jobs are rows of a table of ours.)*

**Agents and tokens**

16. Agents work only through the CLI `aghub` and hooks. There is no MCP server.
17. The data format for agents is TOON.
18. The start capsule holds up to 1,000 tokens: what changed, ready tasks, tasks in progress, worktrees, pointers. *(Amended by D58: the cap is 3,000 characters.)*
19. When the hub is unavailable, hooks do not block work and writes of the CLI wait in a local queue.

**Security**

20. Risky actions of an agent need a confirmation by the owner, in the session or on the site; the first answer counts. *(Not built.)*
21. The sign-in to the site and every confirmation use a passkey or Windows Hello.
22. The site is reachable on localhost and, with a sign-in, over Tailscale. *(Tailscale access is not built.)*

**UBT model**

23. A task id is a counter per project with the project key, such as `DEMO-142`. External numbers have a field of their own.
24. The types are Epic, Story, Task, Bug, Decision and Research, plus custom ones.
25. The statuses are open, in_progress, blocked (derived from links), waiting, deferred, watch, done and dropped.
26. All link types of the Beads tracker are accepted.
27. The hierarchy is organisation, project, repository. An organisation is work or personal.
28. Priority is P0 to P4, size is XS to L, hours are optional.
29. Every change records the session, account, model, agent and tokens on its own; an agent never types them.
30. Records of a work organisation are stored in full and only on this PC.

**Memory and graph**

31. The source of truth for memory is the database, and the markdown files are generated from it.
32. An edit of a file reaches the database in two ways: a hook on Write and Edit, and a file watcher. A periodic rescan catches what both missed.
33. The unit of memory is one fact with a type, a validity period, a source, a successor and the time of its last check.
34. Hooks push facts on events, and `aghub find` searches by full text, vectors, links and freshness.
35. The graph holds tasks, memory, rules, skills, agents, hooks, scripts, settings, projects, repositories, sessions, code and documents.
36. Parsers create the links of the graph, and an agent adds a link of meaning with one command.
37. A changed source marks a fact stale. The scheduler runs the checks a fact carries; a small local model checks the rest. *(The local model is not built.)*

**Sync and control**

38. GitHub Issues are synced both ways for the projects that switch it on, merged field by field. *(Not built.)*
39. Azure DevOps items are pulled on a schedule and pushed only on request, always as a diff to confirm. *(Not built.)*
40. The hub sees agent sessions, writes to them, starts and stops them. *(Only the list of sessions is built.)*
41. Actions come from a catalogue: a script, its parameters and a risk level. *(Not built.)*
42. Notifications go to Windows and a Telegram bot with buttons. *(Not built.)*
43. Everything is imported, closed items included. A local model cuts the cards into facts, and the old files are deleted. *(Amended by D91: code cuts first, and the files stay.)*
44. Projects are found on their own, and the owner confirms them.
45. The CLI accepts the commands of the earlier file-based backlog tool.

**Front end, logs, diagrams, deploy**

46. The front end is a pnpm monorepo with `packages/core` and `apps/web`: React, Vite, Relay, shadcn/ui, React Aria and Tailwind, with translations from the start. The style is that of the JetBrains IDEs: dense, dark and light.
47. Logs use ILogger and OpenTelemetry, go to files and a statistics store, and are shown on the site. *(Built as ILogger to the Windows event log only.)*
48. Diagrams are generated from real data and refresh themselves. A drawing of intent is made in Mermaid.
49. A deployment follows green tests and a review, and rolls back on its own when the new version does not start.

**Scope and process**

50. The first release was the task core, CLI and import, capsule and hooks, memory as facts, graph and freshness, and a small site.
51. A part of the product goes through specification, architecture, review and plan before its code.
52. Agents file tasks themselves, with a discovered-from link, a by-agent label and a search for duplicates first. The site has a filter to review them.
53. The history of tasks and facts is kept forever. Raw statistics are kept for one year.
54. In a project that uses it, the hub takes the place of an earlier task tracker.
55. The code is written to be published. Paths, names, projects and the rules of an organisation are settings and data, never code.

**Added after the first round**

56. The site supports 2560x1440, 1920x1080 and one phone, with a layout for each class. *(The phone layout is not built.)*
57. The visual design is made in a design tool, from one description of the product, the screens, their states and the sizes.
58. The cap of the capsule is counted in characters, not tokens. It started at 2,000 and is 3,000 today.
59. A task created while the hub is down gets a placeholder `<KEY>-?<6 characters>`. After the replay the session is told the real id, and the placeholder works for 7 days.
60. There are two passkey registrations, one for `localhost` and one for the Tailscale name. *(Only `localhost` is built.)*
61. The encrypted export uses `age`. *(Not built.)*
62. Only memory files are generated. Rules, CLAUDE.md, skills and agents stay files edited by hand, and the graph indexes them.

**Trust boundary and store**

63. The trust boundary is a Windows identity. The core is a service under a local account of its own, and its files are closed to the user the agents run as. Agents reach it only through a named pipe, and a client checks the account of the server before it sends. Supersedes D3 and qualifies D20 and D21.
64. The build order is tasks with CLI, import and hooks; then memory, graph and freshness; then the site.
65. Elevated sessions are trusted. An administrator can take over any file, so the boundary of D63 holds against ordinary processes and mistakes, not against an elevated agent.
66. The store is SQLite: one file opened in the core, one writer, a change log written in the same transaction as each change, FTS5 for full text, and vectors searched in memory. Supersedes D9, supersedes D11, supersedes D12, amends D10, amends D15. Rejected: LocalDB (a second process, no full text), Dolt (a server, and its branches are not needed), PostgreSQL and MariaDB (always-on services), and embedded databases without history or search.
67. History is one change log, `log_Change`, with the row after each change, the changed fields and the provenance. Writes that would bypass it are banned in module code.
68. Statistics are daily JSONL files with aggregates in DuckDB, so the main database stays small. *(Not built; only the JSONL journal of the hooks exists.)*
69. The scheduler is Quartz.NET with its in-memory store and a `sched_Job` table written by the single writer. Amends D15.
70. Vector search is exact, over an int8 copy in a memory-mapped file, with the best 50 scored again in float32. The file is unmapped after 10 idle minutes. An approximate index is worth it only far above today's size.
71. SQLite runs with `synchronous=FULL`, so a confirmed write survives a power cut. The speed is far above the load.
72. Parts that exist only on Windows get a thin interface when another system is needed. *(Today only the transport security has one.)*

**Tasks, CLI and capsule**

73. The first slice is tasks, CLI, import, capsule and hooks.
74. The first slice imports every row of the old backlog, closed ones included. Memory cards become facts in the second.
75. An imported row with the status `decision` becomes a task of type Decision, status waiting, label `needs-owner`. It never enters the ready list of an agent.
76. A backlog moves to the hub in one step: import, a check row by row, and the old tool turns read-only. The old files are removed on evidence, not on a timer.
77. An imported row keeps its old number in the external id.
78. The Windows service and the hub account come last in the first slice. During development the core is a console program.
79. The database is not encrypted at rest. Its access list protects it, and the risk of a stolen disk is accepted.
80. `aghub` prints TOON by default and JSON with `--json`. There is no output for people; they use the site. The one-time links to the site are the exception: each stands alone on its line, to be clicked.
81. The first verbs are ready, list, show, add, note, claim, close, link, find, capsule and repair-blocked. The fact verbs follow with memory.
82. The capsule holds, in this order: changed, mine, ready (five at most), worktrees, pointers. Rows are dropped from the end when the budget runs out. Tasks that wait for the owner are not in it.
83. The project of a session comes from its directory. An unknown directory gets a capsule without a project and a hint to register it.

**Diagrams**

84. The maps are generated from real data and never drawn by hand: one of the agent setup of the machine, and one per project. Each link names the file it was read from. There is no separate module for them.
85. More kinds of maps are generated: the C4 levels of a project, scenarios step by step, deployment, tables and keys, a dependency matrix, a map of decisions, the hook pipeline, and overlays of live data.
86. The maps are a module of their own, the Atlas. It owns no second copy of the links; its parsers fill the graph and its views read it. Amends D84.

**Operations and next steps**

87. The CLI on `PATH` is the copy beside the service, which only administrators can change. A copy in the user's profile is for development.
88. A backlog import is rolled back only until the first real write to the hub. After that, errors are corrected in the hub, and nothing is exported back.
89. The move of an existing backlog runs in a session of its own, with other live sessions warned first.
90. Memory and graph build on the tasks, and the site builds on all three.

**Memory import**

91. Code cuts a card into facts: a list item or a paragraph is one fact, and the header gives the type. A local model only splits facts longer than three lines. Every source line must land in a fact. Amends D43. *(The model step is not built.)*
92. The database becomes the source of truth of a memory directory only after a first phase in which the files lead and the hub follows. The change needs proof that every file is rendered without a difference.
93. A generated memory file keeps the shape of the card: the same path, name and header, with the body made from the facts in order.
94. Cards in an archive are imported as closed facts. Links to a card that does not exist stay unresolved nodes and are listed.
95. A fact turns stale when the hash of a file, commit or card it cites changes, and the scheduler runs the registered checks.
96. Facts that are equal after normalisation merge into one, shown in every card that held it. Similar facts are listed and merged only after a check.
97. Vectors come from a small local model on the CPU, and no record leaves the PC. The model is chosen by measurement. Without vectors the search uses full text and links.
98. A hook adds a few facts when an agent touches a linked file or task, and never the same fact twice in one session.
99. A fact inherits the type of its card (user, feedback, project, reference) and can have a kind.
100. A card reached through several directory links is imported once, by its real path, and linked to every project that shows it.

**The site**

101. The first site is for desktop windows of 720 px and up: tasks as a list and a board, the task card, facts and memory cards, the import review and the directory switch, the graph in three modes, and the Atlas with eight views. Phone layouts come later. Amends D56.
102. The site takes behaviour and accessibility from React Aria Components and its look from the exported design system, which is replaced as a whole and never edited by hand. Tailwind lays out the pages. Amends D46. *(No export is taken any more: `web/design-system` is edited in place, and only its copies in the web app are never edited.)*
103. The graph and the Atlas use one layout engine written for the hub. It gives the same picture for the same data. There is no layout library and no force simulation.
104. The site can write everything it shows: tasks, facts and memory directories. Each write goes through the service of its module and records the owner and the sign-in session. An outdated revision opens a view of the conflict and never overwrites.
105. The site updates live through GraphQL subscriptions fed by the change log.
106. The site needs a passkey from its first day. The first registration and every recovery use a one-time link, valid for 10 minutes, that `aghub site enroll` prints in an elevated session.
107. The site shows the power mode of the machine and does not switch it.
108. Four details of the design are settled: a selected row is shown by its fill alone, dimmed outlines stay, personal facts without a card are hidden in a work project, and the phone keeps its "more" button.
109. An export of the design is committed on its own, unchanged, and the code is built against that commit. *(See D102: no export is taken any more.)*
110. The core serves the site itself, over HTTP on `127.0.0.1` only, with GraphQL on the same origin. The cookie is `HttpOnly` and `SameSite=Strict`, and every write needs an extra request header.
111. The GraphQL layer calls the services of the modules and reads no table. It uses Relay object ids, keyset paging on every list, and only persisted operations in production.
112. Switching a memory directory, and switching it back, needs a fresh passkey confirmation even in a signed-in session. The site names a missing write right instead of trying.
113. The front end uses pnpm in a pinned version, React 19, Vite, the Relay compiler, and a message catalogue with English only.
114. The site follows the theme of the system by default and offers System, Light and Dark.
115. Vitest tests the shared code and the components, and Playwright runs the site at 2560x1440 and 1920x1080.
116. The site is built in five parts, each accepted on a running hub before the next: foundation, tasks, memory, graph, Atlas.
117. A place that is not built yet is hidden from the navigation.
118. Removing a passkey needs a fresh confirmation with a passkey.
119. The last passkey cannot be removed on the site. The page names `aghub site enroll` as the way to recover.
120. After a session expired and the user signs in again, only edits that were already saved are sent. An open edit stays open with its text.
121. The "Signed out" banner appears as soon as any answer of the hub says that the session expired.
122. After the sign-in the site returns to the page that asked for it, and otherwise to Tasks.
123. An enrolment link that expires while Windows Hello is open is expired. The 10 minutes are strict.
124. Several power modes at once are shown as one item each. More than two become one item with a list.
125. The name of a passkey comes from the device. Renaming comes later. *(Not built.)*
126. Switching a directory from the site needs a fresh passkey confirmation; from the CLI it needs an elevated session.
127. The site reads the power state from a folder made for that file. The hub account can read that folder and nothing in a user profile.
128. An accepted risk: browsers send a cookie to every port of localhost, so another local server the owner opens could receive the session cookie of the site.

**Tasks on the site**

129. Adding a passkey needs a confirmation with an existing one first, so there are two Windows Hello prompts.
130. Projects get one of eight colours in the order of their ids, and the colour stays. Projects from the ninth on share the last one.
131. A project an agent created has no colour until it is confirmed. *(Amended by D184: it is confirmed on the Tasks page.)*
132. The pulse of a changed row is part of the design system. The site draws no pulse of its own.
133. A task that waits for the owner shows the first paragraph of its description as the question, or else its newest note.
134. The status filter of the site uses the status shown, so blocked tasks are not under open. `aghub list --status` uses the stored status.
135. Tasks opens with live tasks, the last changed first, in the project of the address or in all projects.
136. A row that stops matching the filter after a live change stays in place, dimmed, until the filter or the order changes or the page reloads.
137. `aghub history <id>` prints the changes of a task with their provenance, the same as the History tab.
138. The board refuses some moves: nothing is dropped into blocked, and a blocked task cannot go to done or back to open. The service and the CLI allow closing a blocked task.
139. The task inspector does not show candidates for duplicates.
140. The acceptance of the Tasks part includes the passkey settings and the colour of the project in the toolbar.
141. A blocked task that was started is in the board's "in progress" column, so the blocked column can hold fewer tasks than the blocked filter.
142. The task list is not grouped by parent epic, because such groups do not fit keyset pages. *(Not built.)*

**Memory on the site**

143. "Needs check" counts only facts whose check failed, is stale or never ran. A fact without a check does not count.
144. "All projects" in Facts opens the personal memory. Each work organisation is a node of its own, and the two never share a list.
145. A stale fact shows what changed in its source: the commits since the fact was last checked and the diff of the file, read by the hub's own git from local repositories, at most 20 commits and 300 lines. Changes that touch the names in the fact come first.
146. A directory switch shows four steps: compare every byte, keep the originals in the database, mark the directory as the hub's, write the files.
147. A switch that was interrupted shows the state of the database, and the next one starts again from the first step. It runs on when the page is closed.
148. With memory switched off, Facts shows one empty page that names the setting.
149. A conflict offers only the answers that are possible: keep the edit of the file, use the edit in the database, or retire the fact again.
150. Superseding a fact and editing it are one write.
151. Directory comparisons run one at a time and are kept until the memory changes.
152. The acceptance of the switch page compares it with `aghub memory flipped --json`, not with a fixed count.

**Graph on the site**

153. Links between tasks are mirrored in the graph. A link between a personal and a work task counts as work and is shown only where both are visible.
154. The graph can be shown as of a past instant, and the Atlas uses the same reads.
155. Saved graph views, an activity panel in the graph, and actions on a missing target come later. *(Not built.)*
156. The acceptance of the graph includes the small graph on the task card.
157. The graph shows 16 kinds of nodes plus "missing target", and 7 kinds of edges. Every kind in the code maps to one of them.
158. The path mode draws up to three paths of at most six steps that share no node between the ends, shortest first.
159. The graph has three levels of detail, Far, Middle and Near, and no percent zoom.
160. The graph draws at most 200 single edges, the strongest first, and says so in the footer.
161. "All projects" in the graph shows the personal organisations only.
162. The walk, the paths and the search of the graph are capped and say so. The list of edges in the inspector is paged. Amends D111.
163. The order inside a column of the graph and the plus and minus keys follow the design.
164. The acceptance of the graph includes the view as of a past instant.

**Atlas on the site**

165. What a node carries beyond its kind, key and label is kept per source file, and an edge has a field for details. Both have history and go when the file goes.
166. An edge keeps the line it was read from. An edge that only moved to another line is not shown as changed.
167. The server returns the nodes and edges of a view. Groups, levels, layout, counts and marks are computed in the shared code of the site.
168. The views of the Atlas are constants in code. There are no saved views; the address is the saved view.
169. A node whose file changed after the last push is marked "source changed". A view is stale when one of its nodes is, or when its push is older than 24 hours.
170. The as-of arrows of the Atlas step from push to push.
171. The task overlay counts the tasks that are linked to files in a container. A task in two containers counts in both and once in the total.
172. An overlay of live sessions comes later. *(Not built.)*
173. On the map of decisions, one that was superseded or replaced is struck through and names its successor. An amended one is tagged.
174. The check of the live deployment runs in the owner's `aghub atlas push`, never in the hub. It only reads, and it never sends a value that looks like a credential.
175. The Atlas has overlays for commits and tasks. Overlays for tests and lines of code come later. *(The later ones are not built.)*
176. The Atlas has the eight views of D101. The separate generator it grew from is retired.
177. A module whose feature is switched off is marked as planned in the data model.
178. "All projects" in the Atlas shows the personal organisations only. A chosen project adds its organisation.
179. Every Atlas canvas must pass the layout check at both desktop sizes, and the landscape fits 1920 px at the lowest detail.
180. A card on the Atlas home counts the same units as the totals inside its view.
181. A hub that refreshes the Atlas itself writes the same data as the owner's push.
182. The activity list of the Atlas inspector shows pushes only.
183. The installer gives the owner's user read and execute on the binaries, so `aghub` works without elevation. Actions of the owner are still refused at the pipe without it. A git hook can ask the hub to refresh the Atlas.

**Design additions**

184. The owner confirms a project an agent created on the Tasks page. It then gets the next colour. Confirming twice changes nothing.
185. The first step of adding a passkey is valid for two minutes and once. The browser then has five minutes to create the new one.
186. The setting that D148 names is `Memory:Enabled`.
187. A word of a fact counts for the order in D145 when it is an identifier, a path, a file name or a quoted phrase. Plain words and bare numbers do not.
188. At most ten rows pulse per second; the others show only a stripe at the edge. The stripe stays for 60 seconds or until the row is selected.
189. A new row that arrives while the list is scrolled waits behind the "N new" badge.
190. The newer kinds of nodes have their own colours and icons. A C4 node is named by its level, and its colour says what it is made of.

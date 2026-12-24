# Agents Hub - architecture

How the hub is built today. What it does for its users is in [spec.md](spec.md); decision numbers (D1, D2, ...) refer to section 8 there. Installing and running it is in [operations.md](operations.md). The section numbers are cited by code and tests, so they stay.

1. [Process view](#1-process-view)
2. [Solution layout](#2-solution-layout)
3. [Transport](#3-transport)
4. [Idle and wake](#4-idle-and-wake)
5. [Data](#5-data)
6. [Agent interface](#6-agent-interface)
7. [Scheduler and jobs](#7-scheduler-and-jobs)
8. [Security](#8-security)
9. [Operations](#9-operations)
10. [Testing](#10-testing)
11. [Why SQLite](#11-why-sqlite)
12. [Risks](#12-risks)

## 1. Process view

```mermaid
flowchart LR
  subgraph owner[Owner's user]
    CC[Agent sessions]
    HK[aghub-hook.exe]
    CLI[aghub]
    Q[(offline queue)]
    BR[Browser]
  end
  subgraph hub[Hub account]
    CORE[AgentsHub.Core<br/>Windows service]
    WK[AgentsHub.Worker.Indexer]
    DB[(hub.db)]
  end
  CC -- hook events --> HK
  CC -- shell commands --> CLI
  HK -- gRPC, named pipe --> CORE
  CLI -- gRPC, named pipe --> CORE
  CLI -. hub down .-> Q
  CORE -- replays --> Q
  BR -- "GraphQL, 127.0.0.1" --> CORE
  CORE -- gRPC, named pipe --> WK
  CORE --> DB
```

Two Windows identities (D63). The hub account runs the core and its worker and owns the data. The owner's user runs every agent, `aghub`, the hooks and the browser.

| Process | Lifetime | Holds |
|---|---|---|
| `AgentsHub.Core` | Windows service, delayed start at boot, always on | every module, the only write connection to `hub.db`, the scheduler, the file watchers, the gRPC and GraphQL endpoints, the pages of the site |
| `AgentsHub.Worker.Indexer` | started by the core on the first call, stopped after 10 idle minutes | the embedding model; no data and no access to the database |
| `aghub` | one per command | nothing; writes to the offline queue when the hub is down |
| `aghub-hook.exe` | one per hook event | nothing; a native program, because a hook has a short time budget |

SQLite is a library inside the core, so there is no database process.

## 2. Solution layout

```
src/
  AgentsHub.Core/        the service: hosting, gRPC, GraphQL schema, sign-in, module registration
  AgentsHub.Contracts/   hub.proto, the pipe client, the queue format, pipe security
  AgentsHub.Storage/     SQLite connections, the single writer, the change log, backup
  AgentsHub.Formats/     output formats (TOON, Mermaid)
  AgentsHub.Paths/       path rules shared by both sides
  AgentsHub.Hooks/       the hook events
  AgentsHub.HookExe/     aghub-hook.exe, NativeAOT
  AgentsHub.Cli/         aghub
  AgentsHub.Install/     the installer behind aghub install
  Modules/
    AgentsHub.Ubt/         tasks (Unified Backlog Tracker)
    AgentsHub.Memory/      facts, memory cards, facts pushed to sessions
    AgentsHub.Graph/       nodes and edges, parsers, the indexer, git
    AgentsHub.Atlas/       derived maps
    AgentsHub.Search/      full text, vectors, fusion
    AgentsHub.Sessions/    sessions, the capsule, hook timings
    AgentsHub.Scheduling/  jobs
    AgentsHub.Site/        users, passkeys, one-time links
  Workers/
    AgentsHub.Worker.Indexer/
tests/                   one project per module, plus end-to-end and architecture tests
web/
  apps/web/              the site: React, Vite, Relay
  packages/core/         layout engines, messages, state; no DOM
  design-system/         tokens and styles of the site
tools/                   build gate, git hooks and their installer, the decision map check
deploy/                  the hook settings, the development copy of the CLI
```

Each module owns its tables, marked by a name prefix (`ubt_`, `mem_`, `graph_`, `atlas_`, `sess_`, `sched_`, `site_`), and has its own `DbContext` over the one file. A module never reads another module's tables; it calls that module's service interface in process. Types on the wire are separate from entities.

A project may use only the projects declared for it in `tests/AgentsHub.Architecture.Tests/DeclaredDependencies.cs`. The test checks the project files and the compiled references. `Ubt`, `Site` and `Scheduling` know only `Storage`; the modules above them build on `Ubt` and `Graph`, and the core uses them all.

## 3. Transport

### 3.1 gRPC over named pipes

The core serves gRPC over HTTP/2 on the pipe `agents-hub`: the services `Hub` (tasks, sessions, backup), `HubMemory` (facts, search, graph, Atlas) and `HubGit`.

- **Access.** The pipe is owned by the hub account. The owner's user may read and write, but may not create an instance of the pipe, so an agent cannot serve the hub's name while it runs.
- **Impostors.** While the hub is down any program could open that name. Each client therefore reads the owner of the connected pipe before it sends anything, and compares it with the account of the installed service. A mismatch counts as "hub down".
- **Provenance, not authority.** Each call carries an envelope: session, account, model, agent. It fills the history (D29) and grants nothing. Who the caller is comes from the token of the pipe client.
- **Owner-only calls** need the owner's user in an elevated session (D65).
- **Deadlines.** A command waits 5 s. Hooks have budgets of their own (6.3). A write that misses the hub goes to the queue; a hook returns without effect.

### 3.2 GraphQL for the site

HotChocolate in the core serves the site on the same origin as its pages. The GraphQL layer reads no tables: it calls the modules' service interfaces (D111).

- Relay object ids and keyset connections. The graph's walk, paths and search are the exception: they are capped sets that state their cap (D162).
- A production build accepts only the persisted operations the site was built with.
- Subscriptions over WebSocket follow the change log, so the site shows a write by an agent as it happens (D105).

A transport gate keeps the two sides apart: gRPC answers only on the pipe, and the site only on its port.

### 3.3 Local queue

`%LOCALAPPDATA%\AgentsHub\queue\<yyyyMMdd>.jsonl` holds one line per write: an idempotency key, the command, the envelope and the payload.

- `aghub` opens the file for append only and writes one whole line, at most 4 KB, in one call. Several processes can append at once.
- The core replays the files in order at its start and after a call succeeds again. A line goes through the same validation as a call on the pipe, and it is never the owner's.
- The key makes a replay safe to repeat.
- A new task gets a placeholder id, `<KEY>-?<6 characters>`. Later lines that use it are rewritten. The session is told the real id at its next prompt, and the placeholder works for 7 days (D59).
- A line the hub refuses goes to `<yyyyMMdd>.rejected.jsonl` with the reason.

## 4. Idle and wake

| Thing | Sleeps when | Wakes on |
|---|---|---|
| `AgentsHub.Worker.Indexer` | 10 minutes without a call | the next text to embed |
| Vector matrix | 10 minutes without a search | the next search by meaning |
| Core and `hub.db` | never | |

The core starts the worker, waits for its pipe with a time limit, and restarts it after repeated timeouts. The memory budget of an idle core is in section 5 of the specification.

## 5. Data

### 5.1 Stores

| Store | Holds |
|---|---|
| `hub.db`, SQLite | the tables of every module, the change log, full-text indexes, embeddings |
| `vectors\` beside it | the search matrix, derived from the embeddings |
| JSONL files of the owner's user | the offline queue, hook timings |
| Markdown files | memory cards; generated from the database once a directory is handed over (5.4) |

- **Pragmas:** WAL, `synchronous=FULL`, foreign keys on, a busy timeout of 5 s. SQLite confirms a commit only after it is on disk (D71).
- **Single writer.** `HubWriter` owns the only write connection. Work items wait in a bounded queue and run one transaction at a time. Reads use a pool of read-only connections and never block the writer. So the order of the change log is the order of the commits.
- **Optimistic concurrency.** Every mutable row has a `Revision`. A write names the revision it read; an outdated one is refused, and the caller reads again.
- **Migrations** are EF Core migrations that the core applies at its start, one set per module. They only add, so the previous version can run on a newer database.
- **No truth in triggers.** SQLite rebuilds a table for many changes and drops its triggers. Only full-text indexes use triggers, and those are made again after each migration.

### 5.2 Change log

SQLite has no temporal tables, so the core writes the history itself (D67). `log_Change` gets one row per change, in the same transaction as the change:

- a rising `Seq`, the time, the entity and its id, the operation
- the row after the change, as JSON
- the changed fields with their old values
- the provenance and the organisation

An EF Core `SaveChanges` interceptor writes it. Module code may not use `ExecuteUpdate`, `ExecuteDelete` or raw SQL writes, and a test scans the source for them. A bulk operation is a `HubWriter` method that writes its own log rows.

- **As of an instant:** the last row of each entity at or before it.
- **What changed since the last session:** the rows after the last `Seq` that session's project was shown. The mark moves only when a capsule was delivered.
- **Live updates** of the site read the end of the log.
- **Nothing is deleted.** A task is dropped, a fact gets an end date, a link is marked removed.

A history written by hand can be wrong, so it is checked. The log is append-only, and a test scans the code for that. Every backup replays it: the last logged state of each entity must equal its row. The weekly restore test repeats the check on a restored copy.

### 5.3 UBT tables

| Table | Holds |
|---|---|
| `ubt_Org` | an organisation and its data class, work or personal |
| `ubt_Project`, `ubt_Repo` | projects with their key and next number; the directories that belong to them |
| `ubt_Task`, `ubt_TaskNote` | tasks and their append-only notes |
| `ubt_Label`, `ubt_TaskLabel`, `ubt_Link` | labels and links |
| `ubt_TaskEmbedding`, `ubt_Undo` | derived vectors; the undo steps of the site |

A task's id is the key and a counter, such as `DEMO-12`. Who changed a task is in the change log, not in the row.

**Readiness.** Four link types can block a task: `blocks`, `conditional-blocks`, `waits-for` and `parent-child`. `IsBlocked` is stored and recomputed in the same transaction as each change of a status or link, for the task and everything that depends on it. A link that would close a cycle is refused. `aghub repair-blocked` recomputes all of them.

### 5.4 Memory tables

| Table | Holds |
|---|---|
| `mem_Fact` | a fact: text, why, how to apply, type, kind, validity, source, successor, checks, stale state |
| `mem_Card`, `mem_CardFact`, `mem_CardVisibility`, `mem_Directory` | cards, their facts in order, and the directories that show them |
| `mem_IndexLine`, `mem_NestedIndex` | the lines of `MEMORY.md` |
| `mem_GeneratedFile`, `mem_Conflict` | what the hub last wrote or read of each file; edits a file replaced |
| `mem_FactEmbedding` | derived vectors |
| `mem_PushTurn`, `mem_PushedFact`, `mem_HintedFact`, `mem_FactUsage` | what each session was sent, and which facts were used after |

**Import.** Code cuts a card into facts: a list item or a paragraph is one fact, and the header gives its type. The import checks that every source line landed in a fact. Facts equal after normalisation merge into one, shown in every card that held it (D91, D96).

**Two phases of a directory (D92).** First the files are the truth, and the hub reads each changed one again. After a *flip* the database is the truth and the card files are generated from it, with the same names and shape (D93). A flip is refused unless every file renders byte for byte.

**Back-flow.** In both phases an edit of a file reaches the database: a hook reports the write at once, a file watcher sees it within seconds, and a job reads everything again as a catch-up. The new text is aligned with the facts the card held: an unchanged fact keeps its id, an edited one is updated, a missing one is retired, new text is a new fact. When the hub changed the same fact in the meantime, the file wins and the other version is listed as a conflict. The hub knows its own writes by their hash.

`MEMORY.md` is not written by the hub.

### 5.5 Graph tables

`graph_Node` is a kind, a natural key (a path, a task id, a name) and a label. `graph_Edge` joins two nodes and keeps its kind, the origin that made it and the file it was read from. `graph_NodeAttr` holds what a parser knows beyond that. All three are in the change log, so the graph can be shown as of a past instant.

- **Parsers** read solution files, C# source, `hub.proto`, EF models, scripts, hook settings, skills and rules. `aghub graph link` adds an edge by hand.
- **Freshness.** A file node carries the hash of the file, and an edge the hash it was made from. The indexer, the watchers and the hooks compare them. A changed source marks the facts that cite it stale, and the facts that name those, one step further by default.
- **Git** runs only for the configured repositories, with a fixed executable and arguments, inside an AppContainer. Of those repositories it can read only the `.git`.

### 5.6 Search

`aghub find` merges ranked lists with reciprocal-rank fusion (k = 60): tasks by full text, facts by full text, facts by meaning, facts linked in the graph to what the query names, and session summaries. Recency only orders equal scores.

- **Full text** is SQLite FTS5 with bm25.
- **Vectors.** The stored float32 vectors are the truth. A search scans an int8 copy in a memory-mapped file exactly, then scores the best again in float32 (D70). There is no approximate index: a scan of 50,000 vectors took about 1 to 2 ms.
- **Embeddings** come from an ONNX model on the CPU, in the worker. They pause while the machine reports an emergency or an unreadable power state.
- Without a model, or when it is too slow for a query, the search answers from the other lists and says so.

### 5.7 Atlas

The Atlas derives maps from the graph; it keeps no second copy of the links. Eight views: system landscape, project, dynamic (one scenario step by step), deployment, data model, dependency matrix, decisions, hook pipeline.

- **Filling it.** `aghub atlas push` parses the repositories and the setup files as the owner's user and sends nodes and edges. The hub replaces the previous push in one transaction, a *generation* (`atlas_Generation`). It can also refresh what its own account can read.
- **Views** are constants in code (D168). The server returns nodes and edges; grouping, layout and counts are computed in `web/packages/core`, by one layout engine that gives the same picture for the same data (D103).
- **As of** steps between generations (D170).

## 6. Agent interface

### 6.1 CLI

Every command prints TOON by default and JSON with `--json`. `aghub site enroll` and `aghub site signin-link` print the bare link on a line of its own instead of TOON, because a person clicks or copies it. A list is bounded, says how much it left out, and names the command that shows the rest. Exit codes are `0` done, `1` refused, `2` could not run.

`aghub` runs on the normal .NET runtime. The hooks need a faster start, so `aghub-hook.exe` compiles the same hook code to a native program. The installer puts both into one directory, `bin\current\cli`. `aghub hook <event>` runs the same code on the .NET runtime.

### 6.2 Capsule

The capsule is the text a session gets at its start and again after a compaction. Code builds it in one read; no model is involved. It is capped at 3,000 characters.

```text
capsule:
  project: DEMO
  since: "2026-01-13T16:40Z"
  generated: "2026-01-14T09:02Z"
standing[1]{id,text}:
  F-31,Money is stored in cents
changed[2]{id,what,by}:
  DEMO-9,status open->done,"s:1f0c22ab"
  DEMO-12,new Bug P1,owner
ready[2]{id,p,size,title}:
  DEMO-12,P1,S,Refund fails for orders paid in two parts
  DEMO-7,P2,M,Show the delivery date on the order page
```

- **Order:** standing facts, changed, mine, ready (at most five), worktrees, pointers, and a line with the common verbs. Rows are dropped from the end until the text fits.
- **Standing facts** are facts that every session gets. They get at most 900 characters, 200 per fact. Only the owner sets them. What does not fit is named with the command that shows it.
- **Goal.** The first prompt of a session, or the text of its last `/goal`, is kept as one line of at most 300 characters. It is printed again after a compaction or a resume, and with every tenth prompt.
- A session in an unknown directory gets its own tasks, the pointers and a hint to register the project.
- When the hub is down, the hook prints the last capsule from a cache, marked stale.

### 6.3 Hooks

`deploy/hooks.settings.json` holds the settings block for Claude Code. It runs `aghub-hook <event>`. A hook never blocks a tool call and always exits `0`. When its budget runs out it prints nothing.

| Event | What the hub does | Budget |
|---|---|---|
| `SessionStart` | registers the session, returns the capsule | 300 ms |
| `UserPromptSubmit` | notes activity, reports real ids of queued tasks, adds facts linked to what the prompt names | 10 s |
| `PreToolUse` | adds facts whose rule trigger matches the call; it never allows or denies one | 1 s |
| `PostToolUse` of `Read`, `Edit`, `Write` | adds facts linked to the file; reports a write in a memory directory | 300 ms |
| `SubagentStart` | gives a subagent facts that fit its brief | 1.9 s |
| `SessionEnd` | closes the session and releases its claims | 300 ms |

One call adds a few facts at most, and a fact goes to a session once. The facts count as sent only after the hook reported that it printed them. Each run is timed in a journal, which `aghub perf` summarises.

## 7. Scheduler and jobs

Quartz.NET runs inside the core with its in-memory store. Its database store would open a second write connection, which the single writer forbids (D69). The jobs are rows of `sched_Job`, loaded at the start; the last run and its result are written back.

A periodic job that was missed fires once after the start, a few seconds apart from the others. A job never overlaps itself. The jobs and their times are in [operations.md](operations.md#scheduled-jobs). The backup has a timer of its own and does not need the scheduler.

## 8. Security

**What the boundary protects.** An ordinary program of the owner's user, which includes every agent, cannot open `hub.db`, cannot serve the hub's pipe, and reaches the data only through the hub's own calls. An elevated program is outside the boundary: an administrator can take any file (D65).

- **Accounts.** The service runs under a local account that may only log on as a service. The data directory is closed to everyone but that account, SYSTEM and Administrators.
- **What the hub account can read.** Only the directories the settings name. Each right is given by the installer, logged and removed on uninstall.
- **Owner-only actions.** On the pipe they need the owner's elevated session. On the site they need the signed-in owner. Switching a memory directory, merging facts and changing passkeys also need a fresh passkey confirmation (D112, D126).
- **Site.** Kestrel listens on `127.0.0.1` with HTTP; a browser treats `localhost` as a secure context, which passkeys need. The sign-in cookie is `HttpOnly` and `SameSite=Strict`, and it slides for 12 hours. Every write also needs a request header that another site cannot send, and the origin is checked. The content policy allows only the site's own scripts.
- **First sign-in and recovery** go through a one-time link that `aghub site enroll` prints in an elevated terminal. It is valid for 10 minutes (D106).
- **Read-only links** for an agent's browser give a session that cannot write.
- **Accepted risk (D128).** Browsers send a cookie to every port of `localhost`. Another local web server that the owner's browser visits could receive the session cookie and use it outside a browser.
- **Data classes.** Every task, fact and node belongs to an organisation, work or personal. An unknown one counts as work. Work facts are shown only in projects of their organisation, and an edge with a work end is work. The hub sends no records off the machine.
- **Checks of facts** are a fixed list in code (a file exists, a file contains a text, a file hash, a git reference exists). A fact names a check; it never carries a command.
- **At rest** the database is not encrypted (D79). The file's access list protects it; a stolen disk does not.

Not built: approvals of agent actions by risk (D20), and any export, sync or notification that would send data off the machine.

### 8.1 What a scope sees of memory

The site always reads in a scope: one project, one organisation or all. What a scope does not see does not exist for it. `SiteScopes` answers this for every field, and the code cites the rules by number.

- **V1, facts.** A fact is seen when its organisation and project belong to the scope.
- **V2, cards.** A memory card is seen when a directory of the scope shows it and the scope sees every fact the card holds. For a whole directory, V2(a), the scope must own the directory.
- **V3, paths and names.** A path, an organisation's name or a project's key is sent only when the scope sees what it names. Otherwise it is empty, or "(outside this scope)" inside a longer text.
- **V4, writes.** A committed write answers with what the caller's scope sees. A fact that left the scope answers without its links, never as "not found".
- **V5, counts.** Counts use the same sets as the lists, so a hidden row is not counted either.
- **V6, the graph.** Graph and Atlas reads follow the same rules: an unseen fact or card is no node, no edge and no step of a path.

## 9. Operations

- **Install and upgrade** are `aghub install`. A new version is copied from a downloaded package, or built from a checkout, beside the running one and migrates a copy of the database first. It then starts on a private pipe, is checked there, and only after that serves the agents. Until that commit, a failure puts back both the old version and its database.
- **Backup.** The core copies its database with SQLite's backup API once a day, verifies each copy and keeps 14.
- **Logs.** `ILogger` with warnings and errors in the Windows Application event log.
- **Configuration.** The environment values of the service. No path, name or project of the owner is in the code (D55).

[operations.md](operations.md) describes all of it.

## 10. Testing

- xUnit v3 on Microsoft.Testing.Platform, one test project per module. A test that needs a database makes its own `hub.db`.
- **Architecture tests** hold the allowed project references. Other tests scan the source, for example for writes past the change log.
- **End-to-end tests** start the real core and call it through the real `aghub` and hook programs.
- **Rollback test.** The queries of the previous version run on the schema after the new migrations.
- **Security tests** run against the installed service from a non-elevated process: opening the database and the data directory, and creating an instance of the pipe, must all be denied. They run only when asked; see [operations.md](operations.md#security-tests).
- **Web.** Vitest for the layout engines and components, and Playwright on a real core at 2560x1440 and 1920x1080.

Slow and machine-bound tests carry the trait `Category=Integration`.

## 11. Why SQLite

The first design used SQL Server LocalDB with temporal tables. Measurements on one PC led to SQLite with a change log of our own (D66):

| Measure | SQLite | LocalDB 2025 |
|---|---|---|
| Idle memory | 4-5 MB inside the core | 184 MB in a process of its own, with a 256 MB cap |
| Cold start | 23 ms | 575 ms |
| Full-text search | built in | not available |
| 50,000 vectors of 384 numbers, exact search | 0.65-2 ms in memory | 14 ms |
| Writes per second | 1,900 with `FULL`, 62,000 with `NORMAL` | 14,000-20,000 |
| History | written by the core | built in |

The price is the last row: the hub has to write and check its history itself (5.2).

## 12. Risks

| Risk | What limits it |
|---|---|
| A bug in the change log loses history | one write path, an append-only scan, a replay check on every backup and in the weekly restore test |
| A migration rebuilds a table and drops triggers | triggers hold no truth and are made again after each migration |
| A memory file is edited by hand and in the hub at once | content hashes, a rule for who wins, a list of conflicts |
| A wrong "blocked" state hides a task | tests for cycles and long chains, `aghub repair-blocked` |
| A slow or stopped hub delays an agent | deadlines on every call, a hard budget per hook, the offline queue |
| The owner's own elevated agent damages the data | outside the boundary by decision (D65); backups limit the loss |

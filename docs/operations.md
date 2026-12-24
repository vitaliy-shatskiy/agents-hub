# Agents Hub - operations

How to install, configure, upgrade, back up, restore and remove the hub on a Windows PC.

The hub runs as the Windows service `AgentsHub` under a local account of its own. The **owner** is the Windows user who installed it: the user whose agents may call the hub. `<DataDir>` is the data directory, `%ProgramData%\AgentsHub` unless you choose another.

- [The installer](#the-installer)
- [Install](#install)
- [Upgrade](#upgrade)
- [Settings](#settings)
- [Access rights](#access-rights)
- [Site](#site)
- [Restart](#restart)
- [The CLI](#the-cli)
- [Memory directories](#memory-directories)
- [Atlas](#atlas)
- [Import of a backlog](#import-of-a-backlog)
- [Where things live](#where-things-live)
- [Backup](#backup)
- [Restore](#restore)
- [Rollback](#rollback)
- [Logs](#logs)
- [Security tests](#security-tests)
- [Uninstall](#uninstall)

## The installer

The installer is the command `aghub install`. Every verb but `package` needs an elevated terminal. Without `--apply` a verb is a dry run: it prints what it would do and changes nothing. `restart` and `package` are the exceptions: they act at once.

| Verb | What it does |
|---|---|
| `aghub install` | first install, or upgrade of the installed service |
| `aghub install uninstall` | removes the service, the entry in the machine `Path` and the access rights the installer logged |
| `aghub install restart` | restarts the service and checks that it answers |
| `aghub install flip-grant <dir>` | lets the hub write in one memory directory |
| `aghub install flip-revoke <dir>` | takes that right away again |
| `aghub install restore-access <entry>` | writes back the access list a file or directory had before `flip-grant` |
| `aghub install flip-accept <entry>` | keeps an access change you made while the hub owned the directory |
| `aghub install package --version <v> --out <dir>` | builds a clean checkout into the zip of a release; see [CONTRIBUTING.md](../CONTRIBUTING.md#a-release) |

| Exit code | Meaning |
|---|---|
| `0` | done, or a clean dry run |
| `1` | a step failed or something remains; `FAILED` and `REMAINS` lines name it |
| `2` | not elevated, blocked, a damaged package, a missing .NET runtime, or another install run holds the lock; nothing was changed |

A verb takes only its own options. An option of another verb ends the run with exit `2`.

### What it installs

`aghub install` takes the programs from the first of these that exists. The dry run names it.

1. the checkout given with `--repo <checkout>`
2. the package the running `aghub` lies in: an extracted zip, or an installed version that came from one
3. the checkout above the running `aghub`
4. the checkout above the current directory

So a hub installed from a zip needs neither the zip nor a checkout for a change of settings: the installed `aghub` installs its own version again, with the new settings. For the same reason it never upgrades itself; [Upgrade](#upgrade) starts from the new zip.

A hub built from a checkout needs that checkout for every later run. The run builds and installs what the checkout holds, also when it only changes a setting. The exception is a run with `--enable` or `--disable`, which builds nothing.

A package carries the hash of each of its files, and the installer checks them before it changes anything. That finds a damaged or half extracted package. It does not prove where the package came from: compare the zip with the `.sha256` file of the release for that. The programs are not signed.

## Install

An install from the zip needs a Windows PC with an x64 processor, and the .NET Runtime 11 and the ASP.NET Core Runtime 11 for x64:

```powershell
winget install Microsoft.DotNet.Runtime.11 Microsoft.DotNet.AspNetCore.11
```

Optional: the Visual C++ Redistributable, x64, for [search by meaning](#the-embedding-model) (`winget install Microsoft.VCRedist.2015+.x64`), and Node.js 24 or later for `aghub atlas view`.

A build from a checkout needs these instead of the runtimes:

- Windows, x64
- the .NET 11 SDK, with the ASP.NET Core 11 runtime
- pnpm and Node.js 24.15 or later, for the web build
- Visual Studio or its Build Tools with the "Desktop development with C++" workload; the native program `aghub-hook.exe` needs its linker, found through `vswhere.exe`
- Git, to read the version of the checkout

Run it as the owner. That user becomes the only caller the hub accepts. The [README](../README.md#install) shows how to download and check the zip. In the extracted folder:

```powershell
.\cli\aghub.exe install            # dry run
.\cli\aghub.exe install --apply
```

In a checkout:

```powershell
dotnet run --project src/AgentsHub.Cli -- install            # dry run
dotnet run --project src/AgentsHub.Cli -- install --apply
```

Without the runtimes `aghub.exe` does not start, and .NET prints `You must install .NET to run this application`, or `You must install or update .NET to run this application`. When only the ASP.NET Core runtime is missing, the installer itself stops with exit `2` and names it.

`--apply` makes these steps in order:

1. **Account.** A local user `aghub` with a random password that is never shown or stored. An existing user is taken only when an earlier install made it: its password is reset, which destroys data that account encrypted with DPAPI.
2. **Account rights.** The account may log on as a service. It may not log on at the console, through Remote Desktop or from the network.
3. **Data directory.** `<DataDir>` with `data\`, `secrets\` and `bin\`, closed to everyone but SYSTEM, Administrators and the account. The step fails when the directory exists and belongs to anyone but Administrators or SYSTEM, or when it is a link.
4. **Backup directory**, closed the same way when it lies outside `<DataDir>`.
5. **Queue directory.** The account gets write access to the offline queue of the owner.
6. **Hook journal directory.** The account gets read access.
7. **Publish.** The web site, the service, the embedding worker, the CLI and the hook program are copied from the package, or built from the checkout, into `<DataDir>\bin\<version>`.
8. **Event log source** `AgentsHub.Core`.
9. **Service** `AgentsHub`: delayed automatic start, restarted after a failure (5 s, 5 s, then 60 s).
10. **Start.** The run waits up to 30 s for the pipe `agents-hub` and checks that the account owns it.
11. **Link** `<DataDir>\bin\current` to the installed version.
12. **Rights** on the configured directories; see [Access rights](#access-rights).
13. **Site check.** The site must answer on `http://127.0.0.1:18960/healthz`.
14. **Path.** `<DataDir>\bin\current\cli` goes to the end of the machine `Path`. `--no-path` leaves `Path` as it is, and a first install refuses a data directory with a semicolon in its name without that option.

A failed run undoes what it made, newest first. A run that was killed is undone by the next `aghub install --apply`; its journal is `%ProgramData%\AgentsHub\install\first-install.json`.

Open a new terminal afterwards: a running one keeps the old `Path`. The directory holds `aghub` and `aghub-hook`, the program the Claude Code hooks run. When `Path` cannot be written, the install still stands, and a warning names the directory to add by hand. The first visit to the site needs `aghub site enroll`; see [Site](#site).

## Upgrade

The same command upgrades an installed hub. Download, check and extract the new zip as for an install. Then start the `aghub` of the **new** folder, in an administrator terminal there:

```powershell
.\cli\aghub.exe install            # dry run: the plan, step by step
.\cli\aghub.exe install --apply
aghub list                         # tasks still work
```

Plain `aghub` is the installed program: it would install its own version again. An upgrade never touches `Path`.

A hub built from source is upgraded in the directory of its checkout: pull, then run `aghub install` and `aghub install --apply`. To move a hub from the zip to a checkout, add `--repo <checkout>`.

Options that are not given keep the values the service is registered with. The data and backup directories cannot be moved by an upgrade.

What happens:

1. **Preflight.** Versions, service state, free space, memory directories and settings are read. Every problem is listed in a `blocked:` line, and any of them ends the run with exit `2`. The space needed is four times the database on the data drive, twice the installed build for the binaries, and two copies for the backups.
2. **Backup.** The running hub makes a verified copy. Without one, nothing goes on.
3. **Publish.** The new version is copied from the package, or built from the checkout, beside the old one while the old one runs. It then migrates a copy of the backup and verifies it. A problem ends the run with nothing stopped.
4. **Rights** on newly configured directories.
5. **Swap.** The service stops and its database files are copied to `<DataDir>\preswap\<id>\`. The new version starts on a private pipe, where no agent can reach it.
6. **Checks** on the private pipe: the version, the pipe owner, two read commands, and a second verified copy. The number of tasks may not fall, and the schema may only grow. `--allow-schema-change` accepts other schema changes.
7. **Commit and open.** `bin\current` moves to the new version. The service restarts on the normal pipe, and the site is probed.

While the service is stopped or private, agents see a hub that is down: writes wait in the offline queue.

- **Failure before the commit:** the installer puts the stopped database back and starts the previous version.
- **Failure after the commit:** no data is restored. A failed start is finished by the next `--apply`. A failed site check exits `1` and keeps the new version.
- **A killed run** leaves `<DataDir>\bin\swap-journal.json`. The next `--apply` only repairs or finishes that swap and exits `1`. Run it once more to upgrade. Until then each new agent session prints one line that says so.

After a verified upgrade `bin\` keeps the current version and the one it replaced. A directory that a running program uses is left for a later run.

`--reclose-data-dir` resets the access lists of `<DataDir>` while the service is stopped. Use it only to repair them.

## Settings

The settings are environment values of the service, in the registry key `HKLM\SYSTEM\CurrentControlSet\Services\AgentsHub`. Change them with `aghub install`, never by hand: the installer replaces them on each run.

### Install options

| Option | Default | Meaning |
|---|---|---|
| `--account` | `aghub` | the account of the service |
| `--data-dir` | `%ProgramData%\AgentsHub` | data, secrets and binaries |
| `--backup-dir` | `<DataDir>\backup` | verified copies of the database; choose another disk |
| `--queue-dir` | `%LOCALAPPDATA%\AgentsHub\queue` | the offline queue |
| `--hook-journal-dir` | `%LOCALAPPDATA%\AgentsHub\hook-journal` | timings of the hook runs, read by `aghub perf` and a weekly job |
| `--version` | the version of the package, or the short commit id of the checkout | the name of the version directory; a package takes only its own version |
| `--repo` | see [What it installs](#what-it-installs) | the checkout to build |
| `--no-path` | | a first install leaves the machine `Path` as it is |
| `--config-file` | keeps the settings in place | a JSON file with the settings below |
| `--enable`, `--disable` | | turns features on or off, see below |
| `--git-path` | off | the full path of `git.exe`: lets the hub read commits of the configured repositories |
| `--eco-flag-path` | off | the [power-state file](#the-power-state-file): the site shows eco mode, and an emergency pauses the embedding |
| `--agent-usage-snapshot` | off | the [usage report](#the-usage-report) for the Agents page |
| `--agent-usage-task` | `AgentsHubUsageExport` when a report is set | the scheduled task that writes the report |
| `--retain` | `2` on a first install, `1` after an upgrade | versions kept beside the current one |

An empty value (`--git-path ''`) turns an optional feature off and removes the rights it needed.

### Features

Four switches turn parts of the hub on. A first install has all of them off, and the hub then tracks tasks only.

| Switch | Turns on | Needs |
|---|---|---|
| `Graph` | the graph, the Atlas, `aghub graph` and `aghub atlas` | |
| `Memory` | facts and memory cards, `aghub fact` and `aghub memory`, facts in the capsule and in hooks | `Graph` |
| `Search` | `aghub find` over facts, similar facts in the memory report | `Memory` |
| `Scheduling` | the scheduled jobs | `Memory` |

```powershell
aghub install --enable Graph,Memory --apply
```

A run with `--enable` or `--disable` builds nothing. It restarts the installed version with the same backup, checks and undo as an upgrade. A feature turned off keeps its tables. A command of a feature that is off exits `2` and says which switch it needs.

### The settings file

`--config-file <file.json>` holds everything else. The file replaces all settings of an earlier file, so keep it complete. It cannot set the `Hub` keys, the four switches or a value an install option writes.

```json
{
  "Memory": {
    "Roots": [
      {
        "Path": "C:\\Users\\me\\.claude\\projects\\demo-shop\\memory",
        "Org": "Personal",
        "ProjectKey": "DEMO",
        "RepoPath": "C:\\src\\demo-shop"
      }
    ],
    "WorkTerms": { "Contoso": "Work" }
  }
}
```

| Key | Default | Meaning |
|---|---|---|
| `Memory:Roots:<i>:Path`, `:Org` | required | a memory directory and the organisation its facts belong to |
| `Memory:Roots:<i>:ProjectKey`, `:RepoPath`, `:ArchiveMarkers` | none | its project, its repository, and the names that mark archived cards |
| `Memory:WorkTerms:<term>` | none | a fact that holds the term belongs to this organisation |
| `Memory:CheckRoots:<i>` | the roots and their repositories | where a fact's registered check may look |
| `Memory:RescanMinutes` | `15` | how often the memory directories are read again, 1 to 59 |
| `Memory:CheckOverdueMinutes` | `120` | a check that has not held for this long shows as "needs check" |
| `Memory:SimilarThreshold` | `0.92` | how close two facts must be to be listed as similar |
| `Memory:Find:VectorFloor`, `:RecentDays`, `:NoAnswerFloor` | `0.3`, `30`, `0.35` | limits of the search by meaning |
| `Memory:Push:MeaningThreshold` | `0.50` | how close a fact must be to a prompt to be added to it |
| `Memory:AgingDays`, `Memory:AgingSpreadDays` | `45`, `30` | when an unused fact without a source is shown with `check:` |
| `Memory:Cascade:Depth`, `Memory:Cascade:Cap` | `1`, `20` | how far a changed fact marks the facts that name it |
| `Tasks:SimilarThreshold` | `0.82` | how close an agent's new task must be to a live one to be refused as a duplicate |
| `HookPerf:Project` | none | the project the weekly `hook-perf` job files a task in when the hooks got slower; without it the job only reports |
| `Atlas:LandscapeConfig`, `:HarnessOrg`, `:RolesFile`, `:Home` | none | lets the hub read the Atlas's sources itself: the [landscape file](#the-landscape-file), the organisation of the agent setup (required), the roles file, and what `~` stands for |
| `AgentUsage:Exporter` | none | only for a development hub; see [The usage report](#the-usage-report) |

Similarity limits depend on the embedding model. Measure them again after changing it.

The hub refuses to start on a path that is not a full path or a number it cannot read.

### The embedding model

Search by meaning needs the Visual C++ Redistributable, x64 (`winget install Microsoft.VCRedist.2015+.x64`), and a local text embedding model in ONNX format. The repository ships none, and the hub downloads none.

A model works when:

- its ONNX export takes `input_ids` and `attention_mask`. `token_type_ids`, `position_ids` and an empty `past_key_values` cache are filled in when the model asks for them; any other input is refused.
- it gives one vector per text or one per token. An output named `sentence_embedding` is used first, otherwise the first output.
- its tokenizer is a BERT `vocab.txt`, a `sentencepiece.bpe.model` with the ids of XLM-RoBERTa, or a byte-pair `tokenizer.json`. The first of the three that exists is used.

Put `model.onnx`, its external data file if it has one, and the tokenizer into one directory on a local drive. The hub's account must be able to read it, and the installer gives no right on it, so keep it outside your user profile.

The model card names the rest. Look for the pooling (`mean`, `cls`, or the `last` token) and for the text to put before a query and before a document. A model used with the wrong ones still answers, with worse results. When the export pools by itself, the pooling setting changes nothing.

One public model with its settings is EmbeddingGemma 300M, exported as [`onnx-community/embeddinggemma-300m-ONNX`](https://huggingface.co/onnx-community/embeddinggemma-300m-ONNX):

```json
{
  "Embedding": {
    "Enabled": true,
    "ModelDir": "C:\\models\\embeddinggemma-300m",
    "Pooling": "mean",
    "QueryPrefix": "task: search result | query: ",
    "PassagePrefix": "title: none | text: "
  }
}
```

The space at the end of a prefix is part of it.

Turn on `Search`, then add the `Embedding` section to the settings file:

| Key | Default | Meaning |
|---|---|---|
| `Embedding:Enabled` | `false` | needs `Search` |
| `Embedding:ModelDir` | none | the directory with `model.onnx` and its tokenizer |
| `Embedding:ModelName` | the directory's name | the name the vectors are stored under |
| `Embedding:Pooling` | `mean` | `mean`, `cls` or `last`, as the model needs |
| `Embedding:QueryPrefix`, `Embedding:PassagePrefix` | none | text the model expects before a query and before a stored text, at most 200 characters |
| `Embedding:MaxInputTokens` | `512` | longer texts are cut |
| `Embedding:Dimensions` | the model's | needed only when the export does not say its vector size |
| `Embedding:Lowercase` | `true` | lower case before a `vocab.txt` tokenizer; `false` for a cased model |
| `Embedding:Threads`, `Embedding:BatchSize`, `Embedding:MaxBatchChars` | `2`, `8`, `400000` | the load of one model call |
| `Embedding:IdleStopMinutes` | `10` | the worker process stops after this long without a call |
| `Embedding:RefreshMinutes` | `5` | how often new facts are embedded while `Scheduling` is off |
| `Embedding:CallTimeoutSeconds`, `:QueryTimeoutSeconds`, `:ReadySeconds`, `:RecycleAfterTimeouts` | `120`, `2`, `60`, `3` | time limits of the worker |

Changing the model, the pooling or a prefix embeds every fact again. A missing or broken model never stops the hub: `aghub find` answers from full text and links, and says so.

### The power-state file

Eco mode is a state of the machine, not of the hub: a tool of yours writes a small JSON file, and the hub only reads it. Without the file nothing is limited.

```json
{
  "mode": "eco",
  "since": "2026-01-14T18:00:00Z",
  "until": "2026-01-14T21:00:00Z",
  "battery": { "mains": false }
}
```

| Key | Values | Meaning |
|---|---|---|
| `mode` | `eco`, `emergency`, anything else is normal | required |
| `since` | a time in ISO 8601 | shown on the site |
| `until` | a time in ISO 8601 | from then on the mode counts as normal; without it the mode lasts until the file changes |
| `battery.mains` | `true`, `false` | `false` marks the hook runs as made on battery |

Three readers use it:

- **The site** shows an "Eco" item while the mode is `eco` or `emergency`.
- **The embedding** stops in an `emergency`: new facts wait, and `aghub find` answers from full text and links. `eco` does not stop it. A file that exists but cannot be read stops it too, and logs a warning.
- **The hooks** note `eco`, `battery`, `mains` or `unknown` with each run in their journal. They find the file through `AGHUB_POWER_FLAG`, not through the installer option; without the variable they note `unknown`.

`--eco-flag-path` sets the first two. The file needs a folder of its own that holds nothing but files named like it (`power-mode.json`, `power-mode.*`); see [Access rights](#access-rights). Replace the file by a rename, so no reader sees half of it.

### The usage report

The Agents page shows the runs, costs and quotas of your agents from one JSON file. **No program that writes this file is shipped**: without one of your own, leave the options out and the site does not show the page.

`--agent-usage-snapshot` names the file and `--agent-usage-task` the scheduled task that writes it. The task is a plain name in the root folder of Task Scheduler. It runs as you, because it reads files the hub's account cannot. The refresh button of the page starts the task and waits up to 60 s for the file to change.

A development hub can run a Node.js script instead: `AgentUsage:Snapshot` and `AgentUsage:Exporter`, both full paths. The script gets no arguments, must exit with `0` or `1`, and must have changed the file by then. An installed hub always uses the task.

```json
{
  "generated": "2026-01-14T09:00:00Z",
  "sources": [ { "name": "claude", "ok": true, "rows": 1 } ],
  "runs": [
    {
      "ts": "2026-01-14T08:40:00Z", "class": "claude", "model": "sonnet", "status": "ok",
      "costUsd": 0.12, "costEstimated": true, "seconds": 41.5,
      "tokens": { "in": 1200, "out": 300, "cacheRead": 45000, "cacheWrite": 2000 }
    }
  ]
}
```

| Object | Required fields | Optional fields |
|---|---|---|
| the file | `generated` | `sources`, `runs`, `quotas`, `credits`, `down`: lists |
| `sources[]`, what the report was made from | `name`, `ok`, `rows` | `skipped` (malformed rows), `error` |
| `runs[]`, one agent run | `ts`, `class`, `model`, `status`, `costUsd`, `costEstimated`, `seconds` | `effort`, `harness`, `project`, `tokens` with `in`, `out`, `cacheRead`, `cacheWrite` |
| `quotas[]`, a free pool today | `pool` | `usedToday`, `limitToday`, `spent` |
| `credits[]`, a prepaid account | `account`, `grantUsd`, `spentUsd`, `leftUsdEstimate` | `granted`, `expires`, `paceUsdPerDayNeeded` |
| `down[]`, an agent class that does not work now | `class`, `reason` | `lastSeen` |

- `class` is `claude`, `local`, `3p` or `credit`. `status` is `ok`, `failed`, `timeout`, `no_answer` or `error`.
- Times are ISO 8601 with an offset. `ts`, `model` and `seconds` must be present but may be `null`.
- Unknown fields are ignored. One missing required field, or a `null` in a list, makes the whole file unreadable, and the page says so.
- A file over 50 MB is not read. One generated more than an hour ago is shown as stale.
- The directory may hold only the report and its temporary files, `<report>.<number>.<number>.tmp`. Write one of those and rename it over the report.

### Scheduled jobs

With `Scheduling` on, in the time zone of the machine:

| Job | When | What |
|---|---|---|
| `index` | hourly | finds changed files and marks the facts that cite them stale |
| `run-checks` | hourly | runs the registered checks of facts |
| `memory-rescan` | every `Memory:RescanMinutes` | reads changed memory files |
| `embed` | every 5 minutes | embeds new facts and tasks |
| `claim-release` | hourly | frees tasks claimed by a session with no activity for 24 hours |
| `atlas-refresh` | daily at 03:30 | rebuilds the Atlas when the hub reads its sources itself |
| `restore-test` | Sundays at 04:15 | restores the newest backup into a temporary file and checks it |
| `hook-perf` | Sundays at 04:45 | reports on the speed of the hooks |

A job missed while the hub was down runs once after the start.

### Environment variables of the CLI

| Variable | Meaning |
|---|---|
| `AGHUB_PIPE` | the pipe to call, for a development hub |
| `AGHUB_QUEUE_DIR` | another offline queue directory |
| `AGHUB_CALL_DEADLINE_SECONDS` | how long a call may take, at most 60; the default is 5 |
| `AGHUB_POWER_FLAG` | the [power-state file](#the-power-state-file) the hooks note in their journal |
| `AGHUB_HOOK_TRACE` | `1` prints the timing of a hook run to stderr |
| `AGHUB_NODE`, `AGHUB_ATLAS_VIEW` | another Node.js or view bundle for `aghub atlas view` |

## Access rights

The account of the service can read nothing of the owner's by default. The installer gives it exactly what the settings name:

| Where | Right | When |
|---|---|---|
| each memory root | read | always |
| each `RepoPath` | read | with `--git-path` |
| the `.git` of each `RepoPath` | read and execute, for the sandbox git runs in | with `--git-path` |
| the directory of the usage snapshot | read, without its subdirectories | with `--agent-usage-snapshot` |
| the folder of the power-state file | read | with `--eco-flag-path` |

The directory of the embedding model is not in the list: put it where every local account can read.

The owner gets read and execute on `<DataDir>\bin`, so `aghub` runs without elevation.

- Each right is written to `<DataDir>\install-log.json` before it is given, and read back after. An uninstall removes exactly those.
- No right is given on a drive, a user profile, a Windows or program directory, or through a link. Name the real path instead.
- A link inside a memory root must lead into another configured root.
- `--git-path` is refused when anyone but SYSTEM, Administrators or TrustedInstaller can change `git.exe` or a directory above it.
- The usage snapshot needs a directory that holds nothing else.
- The folder of the power-state file must lie outside every user profile. It is closed to everyone but the owner, SYSTEM, Administrators and the hub.

After a run with `--git-path` and `Memory` on, the installer calls `aghub memory git`, which reports whether the hub can run git and read each repository. You can run it at any time.

## Site

The site is at `http://localhost:18960/`. It listens on `127.0.0.1` only.

- **First sign-in.** `aghub site enroll` in an elevated terminal prints a link that registers a passkey. It works once, for 10 minutes. Use the same command when you lost your passkey.
- **More passkeys** are added and removed under Settings, Passkeys. Both ask for an existing passkey first. The last one cannot be removed there.
- **A read-only session for an agent.** `aghub site signin-link [--minutes N]` in an elevated terminal prints a link for a browser an agent controls. The session reads everything and changes nothing. Link and session end N minutes after the link was made: 120 by default, at most 480. Paste the link into the address bar of that browser. A link opened in a browser where the owner is signed in, or followed from another site, is refused and stays unused.
- **The port is taken.** The hub then starts without the site, still serves the agents, and logs an error that names the port. Free it, then run `aghub install restart`. `netstat -ano | findstr :18960` shows the program that holds it; `netsh interface ipv4 show excludedportrange protocol=tcp` shows the ranges Windows reserves.

## Restart

```powershell
aghub install restart
```

Stops the service, starts it, waits up to 30 s for the pipe and checks its owner. If it fails after the stop, the service may be stopped: run it again.

To start with an **empty database**:

```powershell
aghub install restart --wipe-data --i-understand-this-deletes-the-database
```

The hub first makes a verified backup, and nothing is deleted without one. `--no-backup` skips it. Only the database files are deleted; backups, binaries, secrets and the offline queue stay.

## The CLI

Agents and the owner use the `aghub` beside the service: `<DataDir>\bin\current\cli`. Only administrators can change it.

`aghub` checks who owns the pipe before it sends anything. The owner of the pipe must be the account of the installed service. When it is not, `aghub` prints `hub identity mismatch` and treats the hub as down. Without an installed service, or on a pipe the service does not serve, the owner must be the current user; that is development mode.

**When the hub is down**, a write goes to the offline queue and `aghub` says so. A new task gets a temporary id such as `DEMO-?k3f9qz`. The hub replays the queue when it is back and tells the session the real id. A queued write the hub refuses is kept in `<yyyyMMdd>.rejected.jsonl` in the queue directory with the reason, and `aghub` prints a warning. Commands that read exit `2`.

If the queue directory is deleted, the hub loses its access to it. Run `aghub install --apply` again.

**Owner only.** Some commands need an elevated terminal of the owner: `memory import`, `memory report`, `memory merge`, `memory flip` and `unflip`, `atlas push`, `site enroll`, `site signin-link`, standing facts, rule triggers, and removing the label `needs-owner`.

**A development copy** comes from `pwsh -File deploy/publish-cli.ps1`. It goes to `%LOCALAPPDATA%\AgentsHub\cli\<version>`, where any program of the user can change it. Never put that copy on the machine `Path`.

## Memory directories

A memory directory holds markdown cards and an index file, `MEMORY.md`, as Claude Code writes them. List each one under `Memory:Roots`, turn on `Memory`, then:

```powershell
aghub memory import --dry-run    # what would be read
aghub memory import              # cards become facts; no file is changed
aghub memory verify              # exit 0 when every card is in the hub, unchanged
```

After the import the files stay yours. The hub reads each changed file again and never writes to one.

You can hand a directory over to the hub. Its cards are then generated from the facts, and an edit of a file still flows back. This is called a **flip**. It needs the `Scheduling` switch.

```powershell
$dir = "C:\Users\me\.claude\projects\demo-shop\memory"
aghub install flip-grant $dir            # dry run
aghub install flip-grant $dir --apply    # the hub may write in this one directory
aghub memory roundtrip --dir $dir        # exit 0: the hub renders every file byte for byte
aghub memory flip --dir $dir --write
```

A flip is refused while the round trip differs, while the rescan job does not run, or when the hub cannot write a file. If a directory links to a shared one, flip the shared one first.

To go back:

```powershell
aghub memory unflip --dir $dir --write
aghub install flip-revoke $dir --apply
```

`unflip` changes no file. `flip-revoke` first asks the hub whether the directory is unflipped, and refuses without a clear answer. A file whose access you changed in the meantime is left alone and named in a `REMAINS` line. Then either `restore-access <file>` writes the old access list back, or `flip-accept <file>` keeps yours. Run `flip-revoke` again after that.

`aghub memory conflicts` lists edits in the hub that a file edit replaced.

## Atlas

The Atlas reads source repositories and the Claude Code setup of the machine. The hub's account cannot read those, so the owner sends them from an elevated terminal:

```powershell
aghub atlas push --config <landscape.json>            # dry run: counts and size
aghub atlas push --config <landscape.json> --write
```

- A push reads the `RepoPath` of every memory root, and what the landscape file names. `~/.claude.json` is never pushed, because it holds secrets.
- Exit `1` means that a file was missing or could not be read. The rest is still written.
- `--harness-org` names the organisation of the agent setup and of `project.root`, `Personal` by default. It must exist in the hub; `aghub project add` creates it with the first project. `--home` sets what `~` stands for, and `--roles` names another roles file.
- One push replaces the whole Atlas. A push that would drop more than half of it is refused unless `--allow-large-drop` is given.
- A repository that is missing at the moment keeps what the hub already has.
- `aghub atlas refresh` asks the hub to update what it can read itself.

`aghub atlas views` lists the eight views, and `aghub atlas view <name>` prints one as tables and a Mermaid diagram. The second needs Node.js 24 or later.

### The landscape file

A small one, for a Claude Code setup in the user profile and one repository:

```json
{
  "core": { "settings": "~/.claude/settings.json" },
  "sources": {
    "skills": { "dirs": [ { "path": "~/.claude/skills" } ] },
    "agents": { "dirs": [ { "path": "~/.claude/agents" } ] },
    "rules": { "dirs": [ { "path": "~/.claude/rules" } ] }
  },
  "project": { "root": "C:\\src\\demo-shop", "roles": false }
}
```

It is JSON; comments and trailing commas are allowed, and keys the hub does not know are ignored. A path may use `~` and `%VARIABLE%`, and a relative one starts at the folder of the file. A key that is left out reads nothing, unless the table gives a default.

| Key | Default | Meaning |
|---|---|---|
| `core.settings` | none | the Claude Code `settings.json` whose hooks are read |
| `sources.hooks.settings` | `core.settings` | another file to read the hooks from; `false` reads none |
| `sources.hooks.manifest` | none | the manifest of a program that runs several hooks (a hook host) |
| `sources.hooks.host` | none | how the settings call that program: `exe`, the words `run`, `event` and `member`, and a list `wrappers` |
| `sources.skills.dirs`, `sources.agents.dirs`, `sources.rules.dirs` | none | lists of `{ "path": "..." }` |
| `sources.agents.kindWords` | none | a list of other words you use for "agent" |
| `sources.rules.registry` | none | a script that registers rules |
| `sources.plugins.installedFile` | none | Claude Code's `installed_plugins.json` |
| `sources.skills.plugins`, `sources.agents.plugins`, `sources.mcp.plugins` | `true` | also reads these of the installed plugins |
| `sources.tools.root` | none | a folder of scripts in which bare script names are looked up |
| `sources.tools.sharedTier` | `shared` | a folder in it that is searched next; `false` for none |
| `sources.mcp.claudeJson` | none | read only by a hub that reads its sources itself; a push leaves it out |
| `project` | | `false` for no repository besides those of the memory roots |
| `project.root` | two folders above the file | the repository the other `project` keys describe |
| `project.roles` | `planned/roles.json` beside the file | the roles file; `false` for none. A missing one is reported, and the push exits `1` |
| `project.planned` | none | a JSON file of parts that are planned, not built: `subgroups[].nodes[]` with `id`, `label`, `c4` and `builtBy`, and `edges[]` with `from`, `to` and `label` |
| `project.scenarios` | `planned/scenarios.json` beside the file, if it exists | the scenarios of the dynamic view; `false` for none |
| `project.sessions` | none | a list of full-path patterns of session summaries |
| `project.probe` | `true` | compares the installed service with the repository's install script, reading only; `false` skips it |

The roles file tells the parsers what the code does not. Every key is optional, and what is left out is not drawn:

| Key | Meaning |
|---|---|
| `dirs.tests` | the folder of the test projects |
| `files.spec`, `files.install` | the specification with the decisions, and the install script |
| `spec.heading`, `spec.citation` | the heading over the numbered decisions, and the letter that cites one, such as `D` |
| `spec.superseded`, `spec.amended` | lists of the words that mark a decision as such |
| `markers.logEntityAttribute`, `markers.changeLogTable`, `markers.hookRunType` | the attribute of a logged entity, the change-log table, the parameter type of a hook handler |
| `deploy.pipeSetting` | the service setting that carries the pipe name |
| `stores[]` | a store on disk: `id`, `label`, `sub`, `classes`, `fileUsers` |
| `access[]` | a class that reads or writes the database: `class`, and `kind` `read` or `write` |

A complete pair is in [`tests/AgentsHub.Atlas.Tests/Fixtures/cafe-repo/tools/landscape`](../tests/AgentsHub.Atlas.Tests/Fixtures/cafe-repo/tools/landscape/landscape.config.example.json).

## Import of a backlog

`aghub import backlog` brings the rows of a `backlog.jsonl` file into a project:

```powershell
aghub import backlog --file <backlog.jsonl> --project DEMO --dry-run
aghub import backlog --file <backlog.jsonl> --project DEMO
aghub import verify  --file <backlog.jsonl> --project DEMO
```

`--open-threads <card.md>` adds the open items of a markdown card. A conflict writes nothing. `verify` compares every field and exits `0` only when all match. Imported rows count as history: they do not appear as changes in the next session, unless `--keep-changes` is given.

## Where things live

| What | Where | Who can read it |
|---|---|---|
| Database `hub.db`, with `-wal` and `-shm` | `<DataDir>\data\` | the account, SYSTEM, Administrators |
| Search vectors, site keys | `<DataDir>\data\vectors\`, `<DataDir>\data\keys\` | same |
| Backups | the backup directory | same |
| Secrets (none yet) | `<DataDir>\secrets\` | same |
| Binaries and the pages of the site | `<DataDir>\bin\<version>\` | also the owner; only administrators change them |
| Database copies of upgrades | `<DataDir>\preswap\` (the newest are kept), `<DataDir>\failed-swap\` (never deleted) | the account, SYSTEM, Administrators |
| Settings | registry, `Services\AgentsHub\Environment` | everyone reads, administrators write |
| Offline queue | `%LOCALAPPDATA%\AgentsHub\queue\` | the owner and the account |
| Caches and hook timings | `%LOCALAPPDATA%\AgentsHub\` | the owner |

An elevated program of the owner can open all of it. The boundary holds against ordinary, non-elevated programs, which includes agents.

## Backup

The hub copies its own database while it runs.

```powershell
aghub backup          # the newest copy
aghub backup --now    # make one now
```

```text
backup:
  last: "C:\\ProgramData\\AgentsHub\\backup\\hub-20260114-091500Z.db"
  at: "2026-01-14T09:15Z"
  verified: true
  copies: 14
```

- **When:** once in 24 hours. The first look is two minutes after the start, then hourly. A failed attempt is tried again at the next look.
- **Verified** means that the copy passes SQLite's integrity check, every table has as many rows as the source had, and every row equals its last entry in the change log. A copy that fails is kept as `.bad` and is not a backup.
- **Kept:** the 14 newest verified copies and the 3 newest `.bad` files.
- **Restore test:** once a week the newest copy is restored into a temporary file, migrated and checked. The result is in `restore-test.json` beside the copies and in the status bar of the site.

Exit `0`: the newest copy is verified. Exit `1`: it is not, or there is none. Exit `2`: the hub is down or has no backup directory.

A copy on the same disk does not survive that disk. Point `--backup-dir` at another one.

## Restore

**After a failed upgrade** the installer restores by itself. It puts back the database as the previous version left it and keeps the migrated one in `<DataDir>\failed-swap\<id>\`. A line that starts with `ALARM` means that writes reached the new version before the undo. They are only in that kept file; read them there and make them again by hand. If the restore itself fails, the service stays stopped. Fix the cause the line names and run `aghub install --apply`.

**By hand**, from a verified backup, in an elevated terminal. Everything written after that copy is lost, so keep the current files:

```powershell
sc.exe stop AgentsHub
$data = "$env:ProgramData\AgentsHub\data"
New-Item -ItemType Directory "$data\before-restore" | Out-Null
Move-Item "$data\hub.db*" "$data\before-restore\"
Copy-Item "<backup directory>\hub-<stamp>Z.db" "$data\hub.db"
sc.exe start AgentsHub
aghub list --status all
```

Wait until the service has stopped before moving the files. No `hub.db-wal` or `hub.db-shm` may stay beside the restored file: they belong to the old one. The hub migrates an older copy when it starts.

## Rollback

The version an upgrade replaced stays in `<DataDir>\bin\`. To go back to it:

```powershell
sc.exe stop AgentsHub
sc.exe config AgentsHub binPath= "`"$env:ProgramData\AgentsHub\bin\<previous version>\AgentsHub.Core.exe`""
sc.exe start AgentsHub
```

Migrations only add to the schema, so the previous version runs on the newer database. `RollbackSchemaTests` checks this for the tables and columns that version reads and writes. It cannot check the older program's own code, so make a backup before an upgrade when you need a sure way back.

## Logs

The service writes warnings and errors to the Windows Application event log:

```powershell
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'AgentsHub.Core' } -MaxEvents 20
```

`sc.exe query AgentsHub` shows the state of the service. A service that stops right after its start has logged the reason there.

`aghub perf` shows how long the Claude Code hooks took.

## Security tests

These tests check the installed service from the outside: a non-elevated program of the owner cannot open the database or the data directory, or serve the hub's pipe. Run them from an elevated terminal in the checkout. One of them restarts the service.

```powershell
$env:AGHUB_SECURITY_TESTS = '1'
dotnet test --project tests/AgentsHub.EndToEnd.Tests --filter-class "*SecurityTests"
$env:AGHUB_SECURITY_TESTS = $null
```

Without the variable they are skipped.

## Uninstall

```powershell
aghub install uninstall                                          # dry run
aghub install uninstall --apply                                  # the service and the logged rights
aghub install uninstall --remove-account --apply                 # and the account
aghub install uninstall --remove-account --remove-data --apply   # and <DataDir>
```

- Without `--remove-account` the account stays. Without `--remove-data` the database, the backups and the binaries stay. The dry run and the run both name what stays and the flags.
- `%LOCALAPPDATA%\AgentsHub` always stays: your own queue, hook journal, caches and project list.
- `--remove-data` also deletes a backup directory inside `<DataDir>`. One outside is never deleted; the run names it.
- The installed `aghub` can run the full uninstall itself. Its own files are in use then, so they move to `<DataDir>.removed-<id>`, and Windows deletes that directory at its next restart. You can install again before the restart.
- A file that another program uses stays, and the run names that program and exits `1`. Close the program, then delete `<DataDir>` yourself.
- `--remove-data` deletes only a directory of the hub: the one the service is registered with, or one that holds `bin\` and `data\` with `install-log.json` or `data\hub.db`. It never deletes a drive root, a link, a user profile or a system folder. Otherwise the run changes nothing and exits `2`. If an earlier uninstall left only part of `<DataDir>`, delete it yourself.
- Ctrl+C while the run waits for a file ends the wait. The run still prints what it removed and what is left, and exits `1`.
- A directory the hub still owns (see [Memory directories](#memory-directories)) blocks the run. Unflip it first, or pass `--keep-flip-grants`.
- While a logged right cannot be removed, the account and `<DataDir>` stay too, and the run exits `1`.
- Windows keeps the profile of an account that ran a service until the next restart. The run then prints the Windows command that removes the profile after the restart, and exits `0`. A profile that Windows refuses to delete is named with the same command; the rest is removed and the run exits `1`.

Every run with `--apply` also takes `<DataDir>\bin\current\cli` off the machine `Path`, after the service stopped and before its registration goes. While that entry cannot be removed, the run exits `1` and `<DataDir>` stays. The .NET runtimes stay too: other programs may use them.

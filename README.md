# Agents Hub

A local hub for LLM coding agents on one Windows PC: one task tracker, one memory and one map of the code, shared by every project and every agent session.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/tasks-dark.png">
  <img alt="The Tasks screen: thirteen tasks of a web shop with status, priority and size, a question waiting for the owner on the left, the properties of the selected task on the right" src="docs/media/tasks-light.png" width="100%">
</picture>

## What it is

Coding agents forget. Each session starts without knowing what the last one did, which tasks are open, or what was learned about the project. Agents Hub keeps that state in one place and hands it to the agent.

- **Tasks.** Projects, tasks, notes and links with priorities and a computed "blocked" state. Agents ask for the tasks nothing blocks, claim one, add notes and close it. Every change is logged with the session that made it.
- **Memory as facts.** Markdown memory cards are cut into short facts with a type, a source and a history. When a file a fact cites changes, the fact is marked stale.
- **Search.** `aghub find` searches tasks and facts by full text, by meaning (a local embedding model, optional) and by links.
- **Graph and Atlas.** Tasks, facts, files, commits and parts of the code are linked. The Atlas draws maps from those links: projects, components, tables, hooks, decisions.
- **Session context.** Claude Code hooks give each session a short summary at its start and add the facts that belong to the file or prompt at hand.
- **Web site.** A site on `localhost`, signed in with a passkey, shows and edits all of it.

How it is built: a .NET 10 Windows service owns one SQLite database. Agents reach it only through the `aghub` command over a named pipe, and the browser only through `http://localhost:18960/`. Nothing listens on the network. When the service is down, `aghub` queues writes and the hub replays them later.

The hub serves one person, called the owner in the documentation: the Windows user who installed it. It is not a team server.

**Maturity:** its author uses it daily on one machine. There is no promise of compatibility between versions.

## Requirements

To install and run:

- Windows, x64, with administrator rights for the installer
- .NET SDK 10.0.4xx, 10.0.401 or later (`global.json` pins it), and the ASP.NET Core 10 runtime, which the SDK includes
- Node.js 24 or later and [pnpm](https://pnpm.io) on `PATH`, in the version `web/package.json` names
- Visual Studio or its Build Tools with the "Desktop development with C++" workload: the hook program is compiled to native code
- Git on `PATH`

Optional:

- [Claude Code](https://code.claude.com/docs) for the session hooks. Any other agent can call `aghub` directly.
- A text embedding model in ONNX format on disk, for search by meaning; [which models work](docs/operations.md#the-embedding-model)

## Install

There are no prebuilt packages. The installer builds the hub from a checkout and registers it as a Windows service. Open an **elevated** terminal as the user whose agents will call the hub:

```powershell
git clone https://github.com/vitaliy-shatskiy/agents-hub.git
cd agents-hub
dotnet run --project src/AgentsHub.Cli -- install            # dry run: prints the plan, changes nothing
dotnet run --project src/AgentsHub.Cli -- install --apply    # installs
```

The installer creates a local account `aghub` that can only run the service, puts data and binaries under `%ProgramData%\AgentsHub`, and starts the service `AgentsHub`. A failed first install undoes what it made.

Then:

1. Add the directory of `aghub` to the machine `PATH`; the installer does not. In the elevated terminal:

   ```powershell
   $cli = "$env:ProgramData\AgentsHub\bin\current\cli"
   $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment', $true)
   $path = $key.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
   if ($path.Split(';') -notcontains $cli) { $key.SetValue('Path', "$($path.TrimEnd(';'));$cli", 'ExpandString') }
   [Environment]::SetEnvironmentVariable('AGHUB_PATH_ADDED', $null, 'Machine')   # tells running programs that the environment changed
   ```

   Terminals that are already open keep the old `PATH`: open a new one for the next steps, and restart Claude Code.

2. Register a project:

   ```powershell
   aghub project add --key DEMO --name "Demo shop" --path C:\src\demo-shop
   ```

3. For Claude Code, merge the `hooks` block of [`deploy/hooks.settings.json`](deploy/hooks.settings.json) into your Claude Code settings. It calls `aghub-hook`, which lies beside `aghub`.
4. The first visit to the web site needs a passkey. Run `aghub site enroll` in a new elevated terminal and open the link it prints. The link registers your first passkey and works once, for 10 minutes. Without it the site shows only a sign-in page.

A new install tracks tasks only. Memory, graph, search and scheduled jobs are switched on afterwards; see [Configuration](#configuration).

To upgrade, open an elevated terminal in the directory of the checkout, pull and run `aghub install`, then `aghub install --apply`. To remove the hub, run `aghub install uninstall`. Both are described in [docs/operations.md](docs/operations.md), with backup, restore and rollback.

## Usage

`aghub` prints [TOON](https://github.com/toon-format/toon), a compact table format that costs an agent few tokens. Add `--json` for JSON. Commands use the project of the current directory.

What can be worked on now:

```powershell
aghub ready --limit 2
```

```text
ready[2]{id,p,size,title}:
  DEMO-12,P1,S,Refund fails for orders paid in two parts
  DEMO-7,P2,M,Show the delivery date on the order page
more: 5 not shown (7 in all) - aghub ready --limit 7
```

Work on a task:

```powershell
aghub claim DEMO-12
aghub note DEMO-12 --text "The second payment is never summed"
aghub close DEMO-12 --outcome "Refund sums every payment of the order"
```

```text
claimed: DEMO-12
noted: DEMO-12
closed[1]{id,status}:
  DEMO-12,done
```

More commands:

| Command | What it does |
|---|---|
| `aghub add "<title>" --p P2 --size S` | creates a task |
| `aghub show DEMO-12` | one task with its notes and links |
| `aghub link DEMO-7 blocks DEMO-9` | links two tasks; a blocked task leaves `ready` |
| `aghub find "refund"` | searches tasks and facts |
| `aghub history DEMO-12` | who changed what, newest first |
| `aghub fact add --type project --text "..."` | stores a fact (memory switched on) |
| `aghub capsule` | the summary a session would get now |
| `aghub backup` | the newest verified copy of the database |

`aghub --help` lists every command, and `aghub <command> --help` its options. Exit codes are `0` done, `1` refused or found a problem, `2` could not run.

The site is at `http://localhost:18960/` (first visit: `aghub site enroll`), with the places Tasks, Facts, Graph, Atlas and Settings, and Agents once the hub has a [usage report](docs/operations.md#the-usage-report).

The Graph shows what is linked to a task, here two facts and three tasks:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/graph-dark.png">
  <img alt="The Graph around the task about failing refunds: two facts link to it, it blocks two tasks and links to a third" src="docs/media/graph-light.png" width="100%">
</picture>

The Atlas draws the code of a project, here the payment components of the shop and what the selected one uses:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/atlas-dark.png">
  <img alt="The Atlas project view: the Payments module with five components, its caller CheckoutService, and lines from RefundService to PaymentGateway and PaymentStore" src="docs/media/atlas-light.png" width="100%">
</picture>

## Configuration

The service reads its settings from its own registry entry. The installer writes them; you never edit them by hand.

Run the commands below in an elevated terminal in the directory of the checkout. A run without `--enable` or `--disable` also upgrades the hub to what the checkout holds.

**Features** are four switches, off after a first install:

| Switch | Turns on | Needs |
|---|---|---|
| `Graph` | the graph and the Atlas | |
| `Memory` | facts, memory cards, facts pushed to sessions | `Graph` |
| `Search` | search over facts, search by meaning | `Memory` |
| `Scheduling` | hourly and nightly jobs: indexing, checks, memory rescan, restore test | `Memory` |

```powershell
aghub install --enable Graph,Memory            # dry run
aghub install --enable Graph,Memory --apply    # restarts the installed version with the switches on
```

**Memory directories and the embedding model** go into a JSON file of your own:

```json
{
  "Memory": {
    "Roots": [
      { "Path": "C:\\Users\\me\\.claude\\projects\\demo-shop\\memory", "Org": "Personal", "ProjectKey": "DEMO" }
    ]
  },
  "Embedding": { "Enabled": true, "ModelDir": "C:\\models\\my-embedding-model" }
}
```

```powershell
aghub install --config-file C:\hub\hub.json --apply
```

The embedding needs the `Search` switch. Leave the `Embedding` section out until search is on. `ModelDir` holds `model.onnx` and the model's tokenizer file. Most models also need a pooling and two prefixes, which their model card names: [docs/operations.md](docs/operations.md#the-embedding-model) has the keys and a complete example.

**Paths** (`--data-dir`, `--backup-dir`, `--queue-dir` and others) are options of `aghub install`. Every setting is listed in [docs/operations.md](docs/operations.md#settings).

## Development

Besides the [requirements](#requirements), development needs:

- PowerShell 7 (`pwsh`), for the scripts in `tools/` and `deploy/`
- the Chromium that Playwright drives, for the browser tests. Install it after the web dependencies, and again when the Playwright version changes:

  ```powershell
  pnpm --dir web --filter "@agentshub/web" exec playwright install chromium
  ```

Build and format from the repository root.

| Step | Command |
|---|---|
| Build | `dotnet build AgentsHub.slnx` |
| Unit tests | `dotnet test --solution AgentsHub.slnx --filter-not-trait "Category=Integration" --ignore-exit-code 8` |
| All .NET tests | `dotnet test --solution AgentsHub.slnx` |
| Web dependencies | `pnpm --dir web install --frozen-lockfile` |
| Web build | `pnpm --dir web build` |
| Web tests | `pnpm --dir web test` |
| Browser tests | `pnpm --dir web e2e` |
| Format | `dotnet format whitespace AgentsHub.slnx`, `dotnet format style AgentsHub.slnx` and `pnpm --dir web format` |

A development hub runs as a console program beside an installed one, on its own pipe, port and data:

```powershell
pnpm --dir web install --frozen-lockfile
pnpm --dir web build
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project src/AgentsHub.Core -- --Hub:PipeName=agents-hub-dev --Hub:SitePort=18961 "--Hub:WebRoot=$PWD\web\apps\web\dist"
```

In another terminal, set `$env:AGHUB_PIPE = 'agents-hub-dev'` and run `dotnet run --project src/AgentsHub.Cli -- ready`. Development data is in `%LOCALAPPDATA%\AgentsHub\dev`. The same setup is a run configuration in `.run/` for JetBrains Rider.

The development site asks for a passkey of its own. In an **elevated** terminal in the checkout, then open the link it prints:

```powershell
$env:AGHUB_PIPE = 'agents-hub-dev'
dotnet run --project src/AgentsHub.Cli -- site enroll
```

Warnings are errors, except the analyzer rules listed in `AnalyzerFindingsNotAsErrorsUntilFixed` in [`Directory.Build.props`](Directory.Build.props); the web lint allows as many warnings as `--max-warnings` in [`web/package.json`](web/package.json) says, and both only shrink. A project under `src/` may use only the projects declared for it in [`DeclaredDependencies.cs`](tests/AgentsHub.Architecture.Tests/DeclaredDependencies.cs); a test checks it.

Documentation:

- [docs/spec.md](docs/spec.md): what the product does, and the numbered decisions behind it
- [docs/architecture.md](docs/architecture.md): processes, data, transport, security
- [docs/operations.md](docs/operations.md): install, upgrade, settings, backup, restore, uninstall
- [docs/features.md](docs/features.md): every feature, how to reach it, and the test that proves it
- [docs/decision-map.md](docs/decision-map.md): where each decision lives in the code
- [SECURITY.md](SECURITY.md): what the security boundary covers, and how to report a vulnerability
- [web/design-system/README.md](web/design-system/README.md): the design system of the site

## License

Apache License 2.0; see [LICENSE](LICENSE). [NOTICE](NOTICE) names the bundled font and icons, whose licences are in [licenses/](licenses/).

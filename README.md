<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/hero-dark.svg">
  <img alt="Agents Hub. Your coding agents forget everything between sessions. Agents Hub remembers. Agent sessions close a task, note a cause and store a fact; the hub keeps tasks, facts and a map of the code; the next session starts knowing what was learned" src="docs/media/hero-light.svg" width="100%">
</picture>

<h3>A local task tracker, memory and map of the code for Claude Code and other coding agents, on your own Windows PC.</h3>

<p>
  <a href="LICENSE"><img alt="License: Apache-2.0" src="https://img.shields.io/badge/license-Apache--2.0-3DA639"></a>
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-0078D6">
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4">
</p>

<p><a href="#what-it-is">What it is</a> · <a href="#how-it-works">How it works</a> · <a href="#install">Install</a> · <a href="#usage">Usage</a> · <a href="#configuration">Configuration</a> · <a href="#documentation">Documentation</a></p>

</div>

- For a developer who runs Claude Code or other coding agents on Windows, often several sessions at once.
- Without it every session starts from zero: two agents take the same task, and a cause found yesterday is searched for again today.
- With it an agent asks what is ready, claims a task, leaves notes and closes it. The next session reads on from there.
- You watch the work in the browser, change it, and answer the questions the agents leave for you.

<p align="center">
  <a href="docs/media/demo.mp4"><img alt="The task board of a demo shop: an agent claims a task, adds a note and closes it, and two blocked tasks become open; the owner answers a waiting question and opens the graph of the task" src="docs/media/demo.gif" width="100%"></a>
</p>

> [!IMPORTANT]
> Windows only, for one person on one PC. The program is not signed: download it only from the [releases of this repository](https://github.com/vitaliy-shatskiy/agents-hub/releases). Its author uses it daily, but promises no compatibility between versions. An independent project, not affiliated with Anthropic.

## What it is

<table>
  <tr>
    <td width="50%" valign="top">
      <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/feature-tasks-dark.svg"><img alt="" src="docs/media/feature-tasks-light.svg" width="48" height="48"></picture><br>
      <b>Tasks</b><br>
      Projects, tasks, notes and links, with priorities and a "blocked" state the hub works out itself. The history names the session behind every change.
    </td>
    <td width="50%" valign="top">
      <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/feature-facts-dark.svg"><img alt="" src="docs/media/feature-facts-light.svg" width="48" height="48"></picture><br>
      <b>Memory as facts</b><br>
      Markdown memory cards are cut into short facts with a type, a source and a history. When a file a fact cites changes, the fact is marked stale.
    </td>
  </tr>
  <tr>
    <td valign="top">
      <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/feature-search-dark.svg"><img alt="" src="docs/media/feature-search-light.svg" width="48" height="48"></picture><br>
      <b>Search</b><br>
      One command over tasks and facts: by words, by links and, with a local embedding model of your choice, by meaning.
    </td>
    <td valign="top">
      <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/feature-graph-dark.svg"><img alt="" src="docs/media/feature-graph-light.svg" width="48" height="48"></picture><br>
      <b>Graph and Atlas</b><br>
      Tasks, facts, files, commits and parts of the code are linked. The Atlas draws maps from the links: projects, components, tables, decisions.
    </td>
  </tr>
  <tr>
    <td valign="top">
      <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/feature-context-dark.svg"><img alt="" src="docs/media/feature-context-light.svg" width="48" height="48"></picture><br>
      <b>Session context</b><br>
      Claude Code hooks give each session a short summary at its start, then the facts that belong to the file or prompt at hand.
    </td>
    <td valign="top">
      <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/feature-site-dark.svg"><img alt="" src="docs/media/feature-site-light.svg" width="48" height="48"></picture><br>
      <b>Web site</b><br>
      All of it in the browser, on <code>localhost</code> and behind a passkey. A change an agent makes shows at once.
    </td>
  </tr>
</table>

A new install tracks tasks. Memory, graph, search and scheduled jobs are [switched on](#configuration) when you want them.

## How it works

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/how-it-works-dark.svg">
  <img alt="Coding agents call aghub, and Claude Code runs the hooks; both reach the Windows service over a named pipe. The service owns one SQLite database. aghub writes to a queue file while the service is down. The browser reaches the service on localhost, signed in with a passkey" src="docs/media/how-it-works-light.svg" width="100%">
</picture>
</p>

A .NET 11 Windows service under an account of its own owns one SQLite database. Agents reach it only through the `aghub` command and the hooks, over a named pipe; the browser only through `http://localhost:18960/`. While the service is down, `aghub` puts writes into a queue file, and the hub replays them later.

The hub serves one person, called the **owner** in the documentation: the Windows user who installed it. It is not a team server.

## Requirements

- Windows, x64, with administrator rights for the installer
- the .NET Runtime 11 and the ASP.NET Core Runtime 11, x64: the first step below installs both

Optional:

- [Claude Code](https://code.claude.com/docs) for the hooks. Any other agent can call `aghub` directly.
- the [Visual C++ Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist), x64, for search by meaning
- [Node.js](https://nodejs.org) 24 or later, for `aghub atlas view`

## Install

Want your own Claude Code to help? Hand it [docs/setup-with-claude-code.md](docs/setup-with-claude-code.md): it checks the requirements, connects the hooks and tells you which steps are yours.

1. Install the two .NET runtimes:

   ```powershell
   winget install Microsoft.DotNet.Runtime.11 Microsoft.DotNet.AspNetCore.11
   ```

2. Download `agents-hub-<version>-win-x64.zip` and its `.sha256` file from the [latest release](https://github.com/vitaliy-shatskiy/agents-hub/releases/latest). In the folder of the download, compare the hash. Version 0.1.0 stands for yours here:

   ```powershell
   (Get-FileHash agents-hub-0.1.0-win-x64.zip).Hash -eq (-split (Get-Content agents-hub-0.1.0-win-x64.zip.sha256))[0]    # True
   ```

   `True` means that the file is the one of the release. The program is not signed, so Windows cannot name its publisher, and [Smart App Control](https://learn.microsoft.com/windows/apps/develop/smart-app-control/overview) blocks it where that is on.

3. Extract it. `aghub.exe` does not work from inside the zip:

   ```powershell
   Expand-Archive agents-hub-0.1.0-win-x64.zip
   ```

4. Open a terminal with **Run as administrator**, as the Windows user whose agents will call the hub, and go to the extracted folder. See what the installer would do. This changes nothing:

   ```powershell
   .\cli\aghub.exe install
   ```

   `You must install .NET to run this application`, or `install or update .NET`, means that a runtime of step 1 is missing.

5. Install:

   ```powershell
   .\cli\aghub.exe install --apply
   ```

   It creates the local account `aghub`, which can only run the service, starts the service `AgentsHub`, and puts `aghub` on the machine `Path` (`--no-path` leaves `Path` alone). Data and programs go into `C:\ProgramData\AgentsHub`. A failed first install undoes what it made. You can delete the zip and the extracted folder afterwards.

6. Open a **new** administrator terminal: the old one does not know the new `Path`. Register your first project:

   ```powershell
   aghub project add --key DEMO --name "Demo shop" --path C:\src\demo-shop
   ```

7. Get the link for your first visit to the web site, and open it in the browser:

   ```powershell
   aghub site enroll
   ```

   The link registers your passkey. It works once, for 10 minutes. Afterwards the site is at `http://localhost:18960/`.

8. Connect Claude Code: merge the `hooks` block of [`deploy/hooks.settings.json`](deploy/hooks.settings.json) into your `~/.claude/settings.json`, and restart Claude Code.

To upgrade, download and extract the new version, and run **its own** `.\cli\aghub.exe install --apply` in an administrator terminal. The installed `aghub` holds only its own version. To remove the hub, run `aghub install uninstall --apply`. Without `--apply` both only print their plan. [docs/operations.md](docs/operations.md) describes both, with backup, restore and rollback.

### Build from source

A build needs these instead of the two runtimes:

- .NET SDK 11.0.101 or a later 11.0
- Node.js 24.15 or later and [pnpm](https://pnpm.io) 12
- Visual Studio or its Build Tools with the "Desktop development with C++" workload: the hook program is compiled to native code
- Git

In an administrator terminal:

```powershell
git clone https://github.com/vitaliy-shatskiy/agents-hub.git
cd agents-hub
dotnet run --project src/AgentsHub.Cli -- install            # dry run
dotnet run --project src/AgentsHub.Cli -- install --apply
```

Go on with step 6. To upgrade, pull and run `aghub install --apply` in the checkout. Later runs that change a setting need the checkout too.
## Usage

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

Commands use the project of the current directory. They print [TOON](https://github.com/toon-format/toon), a compact table format that costs an agent few tokens; `--json` gives JSON.

<details>
<summary><b>More commands</b></summary>
<br>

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

</details>

The web site has the places Tasks, Facts, Graph, Atlas and Settings, and Agents once the hub has a [usage report](docs/operations.md#the-usage-report).

**The Graph** shows what is linked to a task, here two facts and three tasks:

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/graph-dark.png">
  <img alt="The Graph around the task about failing refunds: two facts link to it, it blocks two tasks and links to a third" src="docs/media/graph-light.png" width="100%">
</picture>
</p>

**The Atlas** draws the code of a project, here the payment components of the shop and what the selected one uses:

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/atlas-dark.png">
  <img alt="The Atlas project view: the Payments module with five components, its caller CheckoutService, and lines from RefundService to PaymentGateway and PaymentStore" src="docs/media/atlas-light.png" width="100%">
</picture>

## Configuration

Four features are off after a first install:

| Switch | Turns on | Needs |
|---|---|---|
| `Graph` | the graph and the Atlas | |
| `Memory` | facts, memory cards, facts pushed to sessions | `Graph` |
| `Search` | search over facts, search by meaning | `Memory` |
| `Scheduling` | hourly and nightly jobs: indexing, checks, memory rescan, restore test | `Memory` |

In an administrator terminal:

```powershell
aghub install --enable Graph,Memory            # dry run
aghub install --enable Graph,Memory --apply    # restarts the installed version with the switches on
```

<details>
<summary><b>Memory directories and the embedding model</b></summary>
<br>

They go into a JSON file of your own:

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

This restarts the hub with the new settings. A hub built from source is also upgraded to what the checkout holds.

The embedding needs the `Search` switch and the Visual C++ Redistributable. Leave the `Embedding` section out until search is on. `ModelDir` holds `model.onnx` and the model's tokenizer file. Most models also need a pooling and two prefixes, which their model card names: [docs/operations.md](docs/operations.md#the-embedding-model) says which models work, and has the keys and a complete example.

</details>

The installer writes the settings of the service; never edit them by hand. Every setting and path option is listed in [docs/operations.md](docs/operations.md#settings).

## Documentation

- [docs/setup-with-claude-code.md](docs/setup-with-claude-code.md): the setup, written for your own Claude Code
- [docs/operations.md](docs/operations.md): install, upgrade, settings, backup, restore, uninstall
- [docs/features.md](docs/features.md): every feature, how to reach it, and the test that proves it
- [docs/spec.md](docs/spec.md): what the product does, and the numbered decisions behind it
- [docs/architecture.md](docs/architecture.md): processes, data, transport, security
- [docs/decision-map.md](docs/decision-map.md): where each decision lives in the code
- [web/design-system/README.md](web/design-system/README.md): the design system of the site
- [SECURITY.md](SECURITY.md): what the security boundary covers, and how to report a vulnerability

## Development

From the repository root:

```powershell
dotnet build AgentsHub.slnx
dotnet test --solution AgentsHub.slnx
pnpm --dir web install --frozen-lockfile
pnpm --dir web build
pnpm --dir web test
```

[CONTRIBUTING.md](CONTRIBUTING.md) has the rest: the tools, the faster test runs, a development hub beside an installed one, and the rules a change must meet.

## License

Apache License 2.0; see [LICENSE](LICENSE). [NOTICE](NOTICE) names the bundled font and icons, whose licences are in [licenses/](licenses/).

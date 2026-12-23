# Contributing

Issues and pull requests are welcome. For anything larger than a fix, open an issue first: the hub serves one person on one PC, and [docs/spec.md](docs/spec.md) says what it is for. Report a security problem privately, as [SECURITY.md](SECURITY.md) describes.

## Requirements

Everything the README names for a [build from source](README.md#build-from-source): Windows, the .NET SDK, Node.js, pnpm, the C++ build tools and Git. Development also needs:

- PowerShell 7 (`pwsh`), for the scripts in `tools/` and `deploy/`
- the Chromium that Playwright drives, for `pnpm --dir web test` and the browser tests. Install it after the web dependencies, and again when the Playwright version changes:

  ```powershell
  pnpm --dir web --filter "@agentshub/web" exec playwright install chromium
  ```

## Build

Run every command from the repository root: `global.json` picks the SDK there.

```powershell
dotnet build AgentsHub.slnx
pnpm --dir web install --frozen-lockfile
pnpm --dir web build
```

The solution build also compiles the hook program to native code for its tests. That step needs the C++ build tools.

## Tests

| Command | What it covers |
|---|---|
| `dotnet test --solution AgentsHub.slnx --filter-not-trait "Category=Integration" --ignore-exit-code 8` | The .NET unit tests. Exit code 8 means a project ran no test; the end-to-end project has no unit test. |
| `dotnet test --solution AgentsHub.slnx` | All .NET tests: the unit tests, and those that need real Git, a spawned program or a running hub. |
| `pnpm --dir web test` | The web type check, the GraphQL artifacts, the design system copy, and the Vitest tests. One of them starts Chromium. |
| `pnpm --dir web e2e` | The browser tests. The command builds the site and the test tools, and each test worker starts a hub of its own. |
| `pwsh -NoProfile -File tools/tests/githooks-prepush.tests.ps1` | The `pre-push` Git hook in `tools/githooks/`. |
| `pwsh -NoProfile -File tools/decision-map/tests/check-decision-map.tests.ps1` | The script that checks the decision map. |

One test project, or one test:

```powershell
dotnet test --project tests/AgentsHub.Graph.Tests
dotnet test --project tests/AgentsHub.Graph.Tests --filter-method "AgentsHub.Graph.Tests.PathTests.Path_ThreeShortest_ShortestFirst"
```

The tests that check an installed service are skipped unless you ask for them; see [Security tests](docs/operations.md#security-tests).

## A development hub

A development hub runs as a console program beside an installed one, on its own pipe, port and data:

```powershell
pnpm --dir web install --frozen-lockfile
pnpm --dir web build
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project src/AgentsHub.Core -- --Hub:PipeName=agents-hub-dev --Hub:SitePort=18961 "--Hub:WebRoot=$PWD\web\apps\web\dist"
```

In another terminal, call it with the CLI of the checkout. A new hub knows no project, so register one first:

```powershell
$env:AGHUB_PIPE = 'agents-hub-dev'
dotnet run --project src/AgentsHub.Cli -- project add --key DEV --name "Hub development" --path $PWD
dotnet run --project src/AgentsHub.Cli -- ready
```

Development data is in `%LOCALAPPDATA%\AgentsHub\dev`. The same setup is a run configuration in `.run/` for JetBrains Rider.

The site is at `http://localhost:18961/` and asks for a passkey of its own. Run this in an **elevated** terminal in the checkout, then open the link it prints:

```powershell
$env:AGHUB_PIPE = 'agents-hub-dev'
dotnet run --project src/AgentsHub.Cli -- site enroll
```

## Rules the build and the tests enforce

- **Analyzers.** Warnings are errors, except the rules listed in `AnalyzerFindingsNotAsErrorsUntilFixed` in [`Directory.Build.props`](Directory.Build.props). That list only shrinks. Fix a finding; do not suppress it.
- **Web lint.** It allows as many warnings as `--max-warnings` in [`web/package.json`](web/package.json) says. That number only goes down.
- **Format.** `dotnet format` owns the C# layout and Prettier the web layout.
- **Banned APIs.** Code under `src/` may not use what [`src/BannedSymbols.txt`](src/BannedSymbols.txt) lists: the system clock, blocking waits and others. The console is banned outside the CLI ([`src/BannedSymbols.Console.txt`](src/BannedSymbols.Console.txt)). Each entry names what to use instead.
- **Layers.** A project under `src/` may use only the projects declared for it in [`DeclaredDependencies.cs`](tests/AgentsHub.Architecture.Tests/DeclaredDependencies.cs). A new dependency between projects is a design decision: add its row in the same change and say why.
- **Tests.** A test that hangs for 60 seconds fails. A test that needs real Git, a spawned program or a read of the whole repository carries `[Trait("Category", "Integration")]`.
- **Lock files.** NuGet and pnpm lock files are committed, and CI restores only what they pin. A change of packages includes its lock files. pnpm refuses a web package version younger than 7 days (`minimumReleaseAge` in [`web/pnpm-workspace.yaml`](web/pnpm-workspace.yaml)).

The decision map is a check you run yourself. Every numbered decision in section 8 of [docs/spec.md](docs/spec.md) has a row in [docs/decision-map.md](docs/decision-map.md):

```powershell
pwsh -NoProfile -File tools/decision-map/check-decision-map.ps1
```

[`.claude/rules/`](.claude/rules) holds the conventions for [code shape](.claude/rules/own-tools-code.md) and [tests](.claude/rules/tests.md). They apply to people as well as to coding agents.

## A release

A release is one zip and its `.sha256` file. `aghub install package` builds both from a clean checkout. It needs the tools of a build, and no administrator rights:

```powershell
dotnet run --project src/AgentsHub.Cli -- install package --version 0.1.0 --out C:\packages
```

The zip holds what the installer would publish, the licences, and `package.json` with the version, the commit and the hash of every file. The command stops with exit `2` when the checkout has changes that are not committed, or when the zip already exists.

The zip of a release is built on GitHub, not on a PC. The maintainer starts the [Release](.github/workflows/release.yml) workflow:

1. In `CHANGELOG.md`, move the entries of `## [Unreleased]` below a heading with the version and the date: `## [0.1.0] - YYYY-MM-DD`. Merge that to `main`.
2. Start the workflow by hand on `main`, with the version. It runs the .NET unit tests, builds the package, and creates the release and the tag `v<version>`, with that section as its notes.

The workflow refuses a version without a dated section, and one whose tag exists.

## Before a pull request

1. Format the code:

   ```powershell
   dotnet format whitespace AgentsHub.slnx
   dotnet format style AgentsHub.slnx
   pnpm --dir web format
   ```

2. Run `dotnet build AgentsHub.slnx`, `pnpm --dir web lint` and every command in the [Tests](#tests) table. [CI](.github/workflows/ci.yml) runs the build, the format and lint checks, the .NET unit tests and the web tests. It does not run the integration tests, the browser tests or the two script tests, so say in the pull request which of them you ran.
3. Add a test that fails without your change.
4. Update the documents the change touches:
   - a feature added, renamed or removed: its row in [docs/features.md](docs/features.md)
   - a setting or an installer step: [docs/operations.md](docs/operations.md)
   - a decision: [docs/spec.md](docs/spec.md) and the decision map
   - a screen shown in the README: its [pictures](docs/media/README.md)
   - anything a user notices: a line under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md)
5. Keep it to one change per pull request, and fill in the template.

## Documentation

- [docs/spec.md](docs/spec.md): what the product does, and the numbered decisions behind it
- [docs/architecture.md](docs/architecture.md): processes, data, transport, security
- [docs/operations.md](docs/operations.md): install, upgrade, settings, backup, restore, uninstall
- [docs/features.md](docs/features.md): every feature, how to reach it, and the test that proves it
- [docs/decision-map.md](docs/decision-map.md): where each decision lives in the code
- [SECURITY.md](SECURITY.md): what the security boundary covers, and how to report a vulnerability
- [web/design-system/README.md](web/design-system/README.md): the design system of the site

Contributions are accepted under the [Apache License 2.0](LICENSE), the license of the project.

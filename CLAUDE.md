# CLAUDE.md - AgentsHub

Instructions for coding agents and contributors. Path-scoped rules load on their own: `.claude/rules/tests.md` (tests), `.claude/rules/own-tools-code.md` (code shape). What the product does and why: `docs/spec.md`; how it is built: `docs/architecture.md`.

## Commands (run from the repo root)

| Step | Command |
|---|---|
| Build | `dotnet build AgentsHub.slnx` |
| Format C# | `dotnet format whitespace AgentsHub.slnx` and `dotnet format style AgentsHub.slnx` (check: `--verify-no-changes`) |
| One test project | `dotnet test --project tests/AgentsHub.Graph.Tests` |
| One test | `dotnet test --project tests/AgentsHub.Graph.Tests --filter-method "AgentsHub.Graph.Tests.PathTests.Path_ThreeShortest_ShortestFirst"` |
| Unit tests only | add `--filter-not-trait "Category=Integration"`; with `--solution` also `--ignore-exit-code 8` (the end-to-end project has no unit test) |
| All .NET tests | `dotnet test --solution AgentsHub.slnx` |
| Web lint | `pnpm --dir web lint` |
| Web format | `pnpm --dir web format` (check: `pnpm --dir web format:check`) |
| Web tests | `pnpm --dir web test` |
| Web build | `pnpm --dir web build` |
| Browser tests | `pnpm --dir web e2e` (builds the site first; needs `pnpm --dir web --filter "@agentshub/web" exec playwright install chromium` once) |

- Build and format only from the repo root: `global.json` pins the SDK there; a command started in another directory may pick a newer SDK, whose analyzers add findings.
- A bare `dotnet format` also reports analyzer findings from the list below and fails its check on them.
- `dotnet format` owns C# layout, Prettier owns web layout; never reformat with Rider cleanup.
- A built test exe runs one test without `dotnet test`: `<Project>.Tests.exe -method "<Namespace.Class.Method>"`.

## Before a merge

All of these pass: `dotnet build AgentsHub.slnx`, `dotnet format whitespace AgentsHub.slnx --verify-no-changes`, `dotnet format style AgentsHub.slnx --verify-no-changes`, `dotnet test --solution AgentsHub.slnx`, `pnpm --dir web format:check`, `pnpm --dir web lint`, `pnpm --dir web test`, `pnpm --dir web e2e`, `pwsh -NoProfile -File tools/tests/githooks-prepush.tests.ps1`, `pwsh -NoProfile -File tools/decision-map/tests/check-decision-map.tests.ps1`.

## Analyzers

- Warnings are errors (`Directory.Build.props`). Fix a finding; never suppress it to go green.
- Temporary exceptions: `AnalyzerFindingsNotAsErrorsUntilFixed` in `Directory.Build.props`. The list only shrinks: a rule leaves it once its findings are fixed; never add one.
- A new EF Core migration: rename its class `_<timestamp>_<Name>` to `<Name>` in both files (S101: Sonar does not read `generated_code`); the `[Migration]` id and the file names stay.
- Web lint runs with `--max-warnings` (`web/package.json`); the budget only goes down.

## Enforced hard rules

- Banned APIs (RS0030, production code): `src/BannedSymbols.txt`; the console outside `AgentsHub.Cli`: `src/BannedSymbols.Console.txt`. Use the replacement the entry names.
- Tests: a test that hangs for 60 s fails (`TestTimeouts.Hang`). A test that needs real git, a spawned program or a whole-repository read is tagged `[Trait("Category", "Integration")]`.
- Layering: a src project may use only the AgentsHub projects declared for it in `tests/AgentsHub.Architecture.Tests/DeclaredDependencies.cs` (ArchUnit layer tests, checked on the project files and the compiled references). A new edge is a design decision: add the row in the same change.

## Local setup

Machine paths and personal tools go into `CLAUDE.local.md` (gitignored).

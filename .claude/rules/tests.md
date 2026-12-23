---
paths: ["tests/**/*.cs", "web/**/*.test.ts", "web/**/*.test.tsx", "web/**/e2e/**/*.ts"]
---
# Tests

- Bar: a unit test runs in milliseconds; over 5 s is a defect unless tagged integration. A test project or vitest suite over 2 minutes is fixed at the cause, never a raised timeout. A test that hangs for 60 s fails (`TestTimeouts.Hang`). Measure: `<Project>.Tests.exe -noAutoReporters -xml <file>`, vitest `--reporter=json`.
- Reuse before you build. Hub with site: `LiveHubFixture` as `IClassFixture` (TestSupport.Hub). Module DB: the project's `<X>TestHost.CreateAsync()` over `TempHubDb.CreateAsync` (TestSupport): each test gets its own file, copied from a per-process template migrated once per context set and `DerivedSpec`; use keys of your own. Git: `GitTestContainer` (assembly fixture) and a history built by one `git fast-import`, never a commit loop. Time: `TempHubDb.Time` / `LiveHubFixture.Time` (`FakeTimeProvider`) and `Advance`.
- `TempHubDb.CreateAsync` keys its template by `HubContextSpec.For<TCtx>` types and the `DerivedSpec` delegates: pass method groups or non-capturing lambdas. A capturing lambda or a hand-built `HubContextSpec` without a context type falls back to a migration per test.
- A test of the migration or start path itself: `TempHubDb.CreateMigratedAsync` (migrates the new file) or `RestartAsync` (migrates again), never the template copy.
- Never copy a per-test `TestHub.StartAsync` / `MemoryHub.StartAsync` from a neighbour: no fixture fits = add one to TestSupport.Hub.
- Integration = real git, a spawned exe (`aghub`, `aghub-hook`, probes), `cmd.exe`/junctions, a listener, a whole-repository read, a wall-clock contract. Tag the class `[Trait("Category", "Integration")]`; `AgentsHub.EndToEnd.Tests` is integration as a project: one assembly trait (`IntegrationProject.cs`), none on its classes. Unit tests take the seam (`GitProcess.VersionProblem`, fakes) instead.
- No `Task.Delay`/`Thread.Sleep` to settle or to wait out a debounce: advance the fake clock, or a bounded poll whose expiry fails the test. `Task.Delay(Timeout.Infinite, ct)` inside a fake is fine.
- No wall-clock assert in a unit test. A linear-time guard proves it by construction (`RegexOptions.NonBacktracking`, a match timeout) or goes to `Category=Perf`. A product deadline (hook budget) is integration and runs in `HookExeRunsAlone` (Cli.Tests) or `HookTiming` (EndToEnd).
- Vitest: no real `setTimeout` waits; `vi.useFakeTimers({ toFake: ["setTimeout","clearTimeout","Date"] })` (see `GraphSearch.test.tsx`) or `findBy*`/`vi.waitFor`. Text over a few characters: `user.paste` or one `fireEvent.change`, never `userEvent.type` of a date.
- Playwright: one hub per worker (`e2e/worker-hub.ts`); never `page.waitForTimeout`, never a `Date.now()` budget; web-first `await expect(locator)`; new locators by role/label/text, no new CSS-class locators.

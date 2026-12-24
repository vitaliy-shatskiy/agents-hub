# Publish

`HubPublisher.PublishAsync` fills a new stage directory (`PublishStage.For` picks it) from one of two sources: it builds the checkout, or copies the package of `PublishRequest.Package` ([Package](../Package/README.md)). The stage checks and all after them are the same. The upgrade's Publish op calls it while the service runs. Build tools run through `IProcesses` by full path (`PublishTools.Find` over `ExecutablePaths.OnPath`); the worker's build stamp comes through `IFiles.ProductVersion`.

## Order invariants

1. The stage must not exist: a publish never writes into a directory a hook may run the CLI from.
2. A package runs no tool: its named files are copied and checked against its manifest, then the checks of step 5. For a build, vswhere.exe in the VS Installer directory is checked first, before the web build: the hook exe's NativeAOT link needs MSVC.
3. The web build next (old dist and Atlas bundle removed, `pnpm install --frozen-lockfile`, `pnpm build`, index.html, the persisted-operation map and its ids, the Atlas bundle checked): a failed web build costs no dotnet publish.
4. `DotnetPublish.Order`: the Indexer worker, then the core into the stage (the core's shared files and web.config win), the CLI into `cli\`, the hook exe into `hook-publish\` with the VS Installer directory on PATH for that call only; only `aghub-hook.exe` moves beside `aghub.exe`.
5. wwwroot from the dist, `atlas-view.mjs` into `cli\`, then the checks: required files, the worker of the core's build with its ONNX native, no test-only file.
6. Any failure removes the stage: an expected one returns `PublishRefused`, a port failure throws after the removal. Nothing outside the stage and the checkout's web build output is written.

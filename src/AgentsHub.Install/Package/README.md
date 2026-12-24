# Package

A package is a published stage with a manifest: `package.json` at its root (format 1, version, commit, and path, size and sha256 of every other file). `aghub install package` makes one as a zip; `aghub install` run from `<root>\cli\aghub.exe` takes its build from the package around it instead of a checkout.

| File | What |
|---|---|
| `PackageBuilder` | publish with the version, trim, licences, checks, manifest, zip and its sha256 file |
| `PackageManifest`, `PackagedFile` | the manifest, its rules, and the check of a directory against it |
| `PackageReader` | the package around a running `aghub.exe`; its manifest and every named file checked |
| `PackageSource` | the checked package, and its copy into a new version directory |
| `PackageRuntimes` | the .NET directory the service starts on, and the shared frameworks missing there |

## Invariants

- `package.json` beside `cli\` makes the directory a package, also when it is damaged: the run stops, it never falls back to a checkout.
- The manifest is read once. The copies in the version directory are checked against those bytes, which are written there as the manifest last, before anything runs from it. So an installed version is a package itself, and a settings run of the installed `aghub` needs nothing else.
- Nothing is written into a package. A file the manifest does not name is not copied.
- A path in the manifest is relative, with `/`, and stays below the root; anything else makes the manifest unusable.
- A file that cannot be read is damaged, never skipped. The hashes find a damaged or half extracted package; they do not prove where it came from.
- The trim keeps `runtimes\win` (the managed `ServiceController` the service needs) and `runtimes\win-x64` (the ONNX native). The stage checks run again after it.
- The needed .NET major version comes from the package's `AgentsHub.Core.runtimeconfig.json`.

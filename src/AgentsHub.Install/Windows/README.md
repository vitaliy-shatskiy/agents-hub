# Windows adapters

One adapter per port interface of `Machine/`; `WindowsMachine.Create()` bundles them with `TimeProvider.System`. Only the verbs' composition root creates them; the install tests never reference this folder (`PortBoundaryTests`). Access lists, links and files are tested on real temporary folders, without administrator rights, in `tests/AgentsHub.Install.Windows.Tests`; the text values of the registry are tested on a scratch key of the current user; services, accounts, LSA rights, owners other than the current user, the rest of the registry, event log, pipes and processes are not: a real install is their check.

## Invariants

- Only `WindowsProcesses` starts a process. Access lists, owners, services, accounts and rights go through the Windows API, never `icacls`, `takeown` or `sc.exe` (`AclArchitectureTests`).
- An entry is opened as itself (`EntryHandle`: `FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT`, `\\?\` past 240 characters): a link's target is never read or written. Tree walks (`EntryTree`) list a link and never descend into it.
- Access lists are edited as raw descriptors in their stored order (`DaclEdits`), never through `DirectorySecurity`, which sorts. Grant, revoke, remove, protect and reset write the own entries with `SetSecurityInfo` on the entry's handle, so children's inherited entries follow, as icacls does; the masks are written as given (Synchronize included by the caller). A new entry goes after the own ones (icacls puts it first): an undo that grants recorded entries back one by one keeps their order.
- `WriteEntry` writes a recorded descriptor as stored with `SetKernelObjectSecurity` (the AI flag with its request bit); `WritePropagated` goes through `SetNamedSecurityInfoW` with the protected or unprotected flag.
- A closed directory outside `<DataDir>` is made with its list in one call (`CreateDirectory`), never closed after: any user may create in `C:\ProgramData`.
- Owner writes enable the restore, backup and take-ownership privileges once per process, as `icacls /setowner` does.
- A password reaches the system only from a `PasswordBuffer` (unmanaged, zero-terminated, zeroed and freed after the one call); never a `string` or `char[]`.
- The junction `bin\current` is replaced in one step: `ReplaceJunction` renames with `REPLACE_IF_EXISTS | POSIX_SEMANTICS`.
- Shared Windows reads live in `AgentsHub.Contracts/Windows` (service key, local users, pipe namespace), reused by the deploy probe of the CLI.

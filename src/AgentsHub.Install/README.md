# AgentsHub.Install

The `aghub install` verbs' library: first install, upgrade and swap, flip grants, uninstall and restart. `AgentsHub.Cli` hosts the verbs; this library holds the steps.

## Machine port (`Machine/`)

Every step reaches the machine only through `InstallMachine`: one interface per kind of machine state, plus the `TimeProvider` every wait runs on.

| Port | What it covers |
|---|---|
| `IServiceControl` | the service's registration and state; create, image path, delayed start, failure actions, start, stop, delete |
| `IAccounts` | the hub account (find, create, password reset, delete), its LSA rights, its profile |
| `IAccessControl` | owners and access lists, read and written without a process; merge grants, exact revokes, protected lists, raw SDDL writes |
| `ILinks` | reparse points opened as themselves, final paths, the `bin\current` junction |
| `IEventLog` | the service's event source |
| `IProcesses` | this process (id, image, user), other processes, waits on exit, child runs with a tree-killing timeout |
| `IFiles` | facts, listings, reads, atomic writes, create-new, moves, copies, tree deletes (also of a tree this program runs from), free space; links never followed |
| `IPipes` | whether a pipe is served, and its server's owner SID and process id |
| `IRegistry` | values under `HKEY_LOCAL_MACHINE`, multi-string lines in order, text with its kind; the broadcast of a changed environment |

## Invariants

- No step calls a Windows API, starts a process or reads the clock except through the port: the tests run unelevated on the recording fakes (`tests/AgentsHub.Install.Tests/Fakes`), and never reference the Windows adapters (`Windows/`, `PortBoundaryTests`), which `tests/AgentsHub.Install.Windows.Tests` runs on real temporary folders. A step that goes on or names what remains catches `PortFailure.Is`: the adapters throw `Win32Exception`.
- A control call sends the request and returns; the step waits for the state on `InstallMachine.Time`, so a fake clock drives every timeout.
- SIDs cross the port as strings; a password crosses it only as a span over memory the caller zeroes, never as a `string`.
- Access-list writes keep the entry order: a grant merges into the account's own entry, a revoke removes the granted rights (an entry that got more keeps Synchronize), and the flip restore writes the recorded SDDL as stored.

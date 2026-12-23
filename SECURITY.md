# Security policy

## Reporting a vulnerability

Report it privately, through GitHub: open the [**Security**](https://github.com/vitaliy-shatskiy/agents-hub/security) tab of the repository and choose **Report a vulnerability**. Please do not open a public issue for it.

Say which version you run (`aghub --version`), what an attacker needs to start with, what they reach, and the steps that show it.

Only the latest release gets fixes: a fix ships as a new release, and [Upgrade](docs/operations.md#upgrade) says how to install it.

## Downloads

The programs are not signed. Download them only from the [releases](https://github.com/vitaliy-shatskiy/agents-hub/releases) of this repository, and compare the zip with the `.sha256` file beside it, as the [README](README.md#install) shows. A matching hash shows that the download is the file of the release. It does not protect against a changed release.

## What the boundary covers

The hub runs as a Windows service under a local account of its own. The boundary is that account. An ordinary, non-elevated program of the user who installed the hub, which includes every coding agent, must not be able to:

- open the database, the backups or any other file in the data directory, except the installed programs in `<DataDir>\bin`, which the user may read and run but not change
- serve the hub's named pipe while the hub runs, or pass for the hub while it is down
- change the installed `aghub` and `aghub-hook` programs
- take an action that is reserved for the owner: enrolling a passkey, handing over a memory directory, pushing the Atlas, setting a standing fact

Also covered:

- **The site.** It listens on `127.0.0.1` only. No task, fact or setting may be read without signing in, and no other web site may write through the browser of a signed-in user. A read-only link must never give a session that writes.
- **Data classes.** The records of a work organisation are shown only in its own projects, and the hub sends no record off the machine.
- **The rights the installer gives.** They must stay within the directories the settings name.

A way around any of these is a vulnerability.

## What it does not cover

These are known and accepted:

- **Elevated programs.** An administrator can take over any file. The boundary does not hold against an elevated program or agent.
- **Data at rest.** The database is not encrypted; the access list of its directory protects it, and a stolen disk does not.
- **Other servers on `localhost`.** A browser sends a cookie to every port of `localhost`. Another local web server that you open could receive the session cookie of the site.
- **What an agent may do by design.** An agent can read and change tasks and facts through `aghub`. The session, account and model it reports go into the history, and they are not proof of who called.

The design behind this is in [docs/architecture.md](docs/architecture.md#8-security), and the tests that check an installed hub are in [docs/operations.md](docs/operations.md#security-tests).

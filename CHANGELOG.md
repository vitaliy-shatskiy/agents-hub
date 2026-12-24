# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). `aghub --version` prints the version and, after the `+`, the commit it was built from. Below 1.0 no version promises compatibility with the one before. See [Upgrade](docs/operations.md#upgrade).

## [Unreleased]

<!-- The commit a release is made from adds its date to the heading below: ## [0.1.0] - YYYY-MM-DD. The Release workflow refuses a heading without one. -->

## [0.1.0] - 2026-12-24

This is the first public version.

### Added

- Tasks with priorities, notes, links and a computed "blocked" state, and a history of who changed what.
- Memory as facts with a type, a source and a history, read from markdown memory cards.
- Search over tasks and facts by full text, by links and, with a local embedding model, by meaning.
- The Graph and the Atlas: what is linked to a task, a fact or a file, and maps of the code.
- The `aghub` command for agents, with an offline queue for writes while the hub is down.
- Claude Code hooks that give each session a short summary and the facts that belong to the work at hand.
- A web site on `localhost`, signed in with a passkey.
- A zip for Windows x64 with its SHA-256 hash. It needs the .NET 11 runtimes, not the SDK or a build. The programs are not signed.
- An installer for the Windows service with upgrade, verified backups, restore after a failed upgrade, and uninstall. It puts `aghub` on the machine `Path`.

[docs/features.md](https://github.com/vitaliy-shatskiy/agents-hub/blob/main/docs/features.md) lists every feature.

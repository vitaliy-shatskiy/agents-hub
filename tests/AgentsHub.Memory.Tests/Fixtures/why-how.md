---
name: commit-style
description: How commit subjects are written
metadata:
  type: feedback
---

Commit subjects describe the diff, not the intent.
**Why:** reviewers read the log, not the ticket.
**How to apply:** start with a lowercase area prefix.

- Keep subjects under 72 characters.
  **Why:** the log view cuts them.

Never amend a pushed commit.

**Why:** a force-push rewrites history others hold.

**Why:** an orphan reason with no fact before it in its section.

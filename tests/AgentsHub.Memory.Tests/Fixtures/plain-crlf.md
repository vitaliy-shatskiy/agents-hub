---
name: printer-queue
description: The shared printer queue and its quirks
metadata:
  type: project
---

The printer drops jobs larger than 40 pages.

- Split long jobs into parts.
- Duplex is off by default.

**Why:** the firmware buffer is small.

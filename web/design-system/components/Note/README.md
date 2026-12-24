# Note

One entry of an append-only thread: the text and who wrote it. `Provenance` is the line under it, and the same line serves history entries and the inspector.

**You provide:** `text` (Markdown, as `Prose`), then the provenance: `who`, `icon`, `session`, `account`, `model`, `tokens`, `at`. `question` marks a note that asks the owner something.

- Notes are append-only: no edit, no delete, no reorder. Oldest first, the field for a new note under the last one.
- `Provenance` prints, in this order: the author (12px icon and name, no avatar), the session as a `SessionChip`, the account, the model in mono, the tokens spent on that turn in mono, the time in mono. It is filled by the system and never typed. 11px, `text-secondary`; only the author's name is `text`.
- Authors: `user` icon for the owner, `agents` for a session or a subagent, `services` for a worker, `cloud` for the hub. A name, never a face.
- `question` puts a "Question for you" chip (`warning`, `user-hourglass`) above the text. Use it on the note that made the task wait for the owner.
- Dates are `DD.MM.YYYY HH:mm`. Relative time belongs to the activity feed only.

Markup: `article.ah-note > span.ah-chip.ah-note__kind + div.ah-prose + span.ah-prov`; provenance `span.ah-prov > span.ah-prov__who > svg + span, span.ah-session, span.ah-prov__item(.ah-mono), time.ah-prov__item.ah-mono`.

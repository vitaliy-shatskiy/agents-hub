# PathText

A file path that may be long: mono, it breaks after a separator and never inside a name unless the name is longer than the line.

**You provide:** `path`, `line` (optional: ":12" in `text-secondary`).

- 12px/16px mono; a `wbr` after every `\\` and `/`; `overflow-wrap: anywhere` only as the last resort. Show the whole path: a cut path is the reason this exists.

Markup: `span.ah-path > text, wbr + span.ah-path__line`.

# Inspector

The details pane for the selected record: title, id and status, then labeled property sections and the actions that apply.

**You provide:** `title`, `id`, `status` (a `TaskStatus`, `Priority`, `Chip`...), `sections` (`{ title, rows: [{ label, value, mono? }], content? }`) and `actions` (buttons). Render it as the body of a right-hand `ToolWindow`, 320 to 420px wide, usually the second pane of a `SplitPane`.

- Section titles use Rider's settings pattern: the title in `body` followed by a `border-subtle` rule to the edge (`.ah-rule-title`). Sections are `space-24` apart.
- Properties are a two-column list: label in `text-secondary`, value in `text`. Rows are 24px = 4 + 16 + 4; a chip as the value makes the row 28px. Mark every id, hash, branch, duration and count `mono`.
- Long values wrap; they are never truncated here, because this is the place to read them in full.
- Long-form text (a description, a fact, a note) goes into a section's `content` wrapped in `.ah-prose`: 13px on a 20px line, one step above the UI text. It is the only place the product uses 13px sans.
- At most one primary button, first in the row, with its key in `kbd`. In a short inspector put the buttons in the `ToolWindow` footer instead of `actions`, so they never scroll out of view. Destructive actions use the `danger` variant and sit last.
- Empty selection: an `EmptyState` with "Select a task to see its details".
- Phone: the same content goes into a `BottomSheet`; do not render a side pane below `bp-phone`.

Markup: `aside.ah-inspector > .ah-inspector__head > h3.ah-inspector__title + .ah-inspector__sub`; `.ah-inspector__section > h4.ah-rule-title + dl.ah-props > dt, dd(.ah-mono)`; `.ah-inspector__actions`.

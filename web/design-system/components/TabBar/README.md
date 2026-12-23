# TabBar

A row of 28px tabs for switching views inside one tool window; the active tab is an outlined `bg-raised` pill, as in Rider's editor tabs.

**You provide:** `tabs` (`{ id, label, icon?, count?, closable?, code?, project?, work?, preview?, unconfirmed? }`), `active`, `onSelect(id)`, `onClose(id)` and a `label` naming the tab list.

- The active tab is marked by fill plus a 1px `border` outline and `aria-selected`, never by text color alone. Inactive tabs are `text-secondary` (dim by default); hover and the active tab are `text`.
- Box math: 28px = 1 + 5 + 16 + 5 + 1 for the text line and the 16px icon alike; `space-6` between icon and label; close glyph 12px in an 18px hit box.
- Put the bar in a `ToolWindow` header (`tabs` prop) right after the title, or at the top of the body with `space-6` inset.
- Labels are nouns: a view name, a file name, a branch. Mono only when the label is an id or a path.
- A tab that holds a record (an editor tab) shows the record, not a view name: `project` (color slot 1 to 8) draws the project badge square, `code` the id in mono (`DM-142`), then the title, cut at 200px with an ellipsis (`.ah-tab__label`), so a record tab is at most 10 + 8 + 6 + the id + 6 + 200 + 4 + 18 + 4px wide (about 300px with a 6-character id). Its tooltip is the whole id and title; a preview tab adds ". Preview tab: it is replaced by the next record you open, until you edit or pin it". An italic label keeps 1px of padding so its last letter is not clipped. `work: true` adds the Work marker after the id; `unconfirmed: true` draws the hollow square of a project with no slot.
- `preview: true` sets the id and the title in italics: the tab was opened by a single click and the next record replaces it, until the record is edited or the tab is pinned. Same rule as Rider's preview tab.
- Closable tabs show a close glyph in `icon-muted`; permanent views do not close.
- Too many tabs scroll horizontally; do not wrap to a second row.
- Keys: `Left` / `Right` move and activate, `Delete` or `Ctrl+W` closes a closable tab. One tab stop for the whole bar.

Markup: `div.ah-tabs[role=tablist] > div.ah-tab(.ah-tab--active)(.ah-tab--closable) > button.ah-tab__main(.ah-tab__main--preview)[role=tab][aria-selected] > span.ah-swatch.ah-project-{n}, svg, span.ah-tab__code, span.ah-chip.ah-work, span.ah-tab__label; then button.ah-tab__close`.

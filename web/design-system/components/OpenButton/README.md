# OpenButton

The one-click way to open what Enter, or a second click on the selected item, opens: at the right end of a row, a tree leaf, a board card.

**You provide:** `onOpen`, `label` ("Open DM-142"), `tip` (default "Open (Enter)").

- 20 x 20, `radius-xs`, the `arrow-up-right` icon 16px in `icon-muted`; hover `bg-active` and `icon`; pressed `bg-chip`. It is hidden (its place kept) until the pointer is over its row or card or the row has the focus.
- Not a tab stop: `Enter` on the row opens. A click on it does not also select or drag its row.
- `DataTable`, `Tree`, `BoardCard` draw it when they get `onOpen`; a diagram node has the same glyph inside the box (`DiagramNode open`).

Markup: `button.ah-open[tabindex=-1][aria-label] > svg`.

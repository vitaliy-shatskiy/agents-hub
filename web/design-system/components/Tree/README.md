# Tree

A 24px-row hierarchy with chevrons, icons and trailing metadata, for repositories, agents by device and nested tasks.

**You provide:** `nodes` (`{ id, label, sub?, icon?, meta?, end?, mono?, struck?, children? }`), `expanded` / `onExpandedChange(ids)` or `defaultExpanded`, `selectedId` / `onSelect(id)` or `defaultSelectedId`, `onOpen(node)`, `onContextMenu(node, at)` and a `label`.

- Box math: 24px = 4 + 16 + 4 for the text line and the icon alike. Chevron and node icon are both 16px with `space-4` between them and the label.
- Rows have `radius-sm`; the selection is inset `space-12` from the island edge, as in Rider.
- Each level indents `space-8`. Leaves keep an empty 16px chevron slot so labels line up.
- `meta` is a short count or state after the label in `text-secondary` ("4 projects", "attached"). `end` is right-aligned: a `Chip`, a `SessionChip` or a count `Badge`.
- Give siblings of the same kind the same icon. The icon says what the node is, never its state.
- Hover highlights, never selects. The first click selects a row; a click on the selected row acts: a branch expands or collapses, a leaf opens (`onOpen`). The chevron toggles at any time. Double click has no meaning of its own.
- Keys: `Up` / `Down` move, `Right` expands or enters, `Left` collapses or goes to the parent, `Enter` opens. One tab stop.
- Loading: `Skeleton variant="tree"`.
- `sub` is a second line under the label in `text-secondary`: counts, a path, one or two small chips. The row grows by 16px on the desktop and to 56px on the phone. `struck` strikes the label through (no longer in force).
- Phone: set `touch` for `size-touch` (48px) rows, 16px text and native 20px icons; replace the tree with a drill-down list when it is deeper than three levels.
- Phone lists: `touch flush` is the list of a view. Top-level branches read as section heads (semibold, the count as `meta`, a tag as `end`); leaves have no chevron slot, so their icon sits under the chevron of the head and every label starts at the same 40px. Keep `selectedId` on the row whose sheet is open and `null` otherwise, so every tap calls `onSelect`; there toggle a head in `expanded` and open the `BottomSheet` of a row. Only a tap on the chevron toggles a head by itself. A row that stands for the rest ("Show all 134") is a leaf with the `more-options` icon.

- `onContextMenu(node, { x, y })`: a right click, `Shift+F10` or the Menu key on a row asks the screen for that row's menu, at the pointer or 24px into the row and 2px under it. The row is not selected by it (a project row would change the scope). Open a `ContextMenu` at that point; its first item is the row's main action ("Confirm project" for an unconfirmed project).
- With `onOpen`, a leaf shows an `OpenButton` at the end of its row on hover and focus (after the counts, 4px from the end); one click opens. `openButton={false}` leaves it out.

Markup: `ul.ah-tree(.ah-tree--touch)(.ah-tree--flush)[role=tree] > li.ah-tree__row(.ah-tree__row--two)[role=treeitem][aria-level][aria-expanded][aria-selected]` with `--ah-depth` set inline; `span.ah-tree__chevron`, `.ah-tree__icon`, `.ah-tree__label(.ah-tree__label--struck)` or `span.ah-tree__text > .ah-tree__label + span.ah-tree__sub`, `.ah-tree__meta`, `.ah-tree__end`.

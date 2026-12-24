# PaneHandle

The gap between two islands of the shell that the owner drags to resize one of them: the left column, the right column, Waiting for you over the tree.

**You provide:** `size` (px; or `getSize()` while the pane has no size of its own), `onSize(px)`, `onReset()`, `min`, `max`, `edge` (`end`: the handle is at the end of the pane it sizes, a left column or an upper pane; `start`: at its start, a right column), `orientation` (`vertical` default, `horizontal`), `label`.

- It is the 5px gap (`gap-island`) and takes the pointer 2px beyond each side (9px). Nothing at rest; hover a 3 x 24px grip in `border-strong` at its middle; dragged or focused a 1px `focus-ring` line along the whole gap; the page keeps `col-resize` (`row-resize`) while dragged.
- Put it inside the pane it sizes with `ah-pane-handle--at-end`, `--at-start` or `--at-bottom`: it then stands in the gap beside the pane, out of the pane's layout.
- Limits are the screen's: left column 220 to 480px, right column 260 to 560px, Waiting for you 96px to the column less 160px; the centre keeps 480px. A pane stops at its minimum; dragging never collapses it.
- Keys: a focusable `role="separator"` with its value; arrows 16px, `Shift` 64px, `Home` / `End`, `Enter` or a double-click: `onReset` (the default). Tooltip "Drag to resize, double-click to reset".

Markup: `div.ah-pane-handle(.ah-pane-handle--h)(.ah-pane-handle--dragging)[role=separator][aria-valuenow]`.

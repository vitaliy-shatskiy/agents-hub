# SplitPane

Two panes with a draggable 5px gap between them: the list and its inspector, the tree and the table.

**You provide:** `first` and `second` (usually two `ToolWindow`s; two children work too), `direction` (`row` default, `column`), `defaultSize` of the first pane in px (or `size` / `onSize(px)` to control it), `min`, `max` and a `label` for the handle; `sized="second"` when the px size belongs to the second pane; `collapsed` (`first`, `second`, `both`) when a pane is collapsed.

- The handle is the `gap-island` itself, so islands keep Rider's 5px spacing and nothing is drawn at rest. On hover a 3 x 24px grip appears in `border-strong`; while dragging or focused it is `focus-ring`.
- The first pane has the fixed size, the second takes the rest. Put the pane the user resizes on purpose (tree, inspector) first, or use `direction="column"` for a bottom log.
- `sized="second"` for a bottom or right panel: the second pane keeps its px size and the first one takes the rest (an inspector over an activity feed, a list over a log).
- `collapsed` names the pane whose `ToolWindow` is collapsed: it shrinks to its 40px header, the other pane takes the room and the handle becomes a plain 5px gap. With `both` the two headers stack at the start.
- One pane: when `second` is missing (`null`, `false`, or a child left out by a condition) the first pane fills and there is no handle, so a screen can leave out a tool window (the MVP has no Activity on Facts and Graph) without another layout.
- `otherMin` (default 120px): the other pane never gets smaller; the sized pane's maximum is also capped by the room of the split, measured as it changes, so a drag never squeezes a pane away.
- The handle takes the pointer 2px beyond each side of the gap (9px), its tooltip says "Drag to resize, double-click to reset", and while it is dragged the page keeps the resize cursor and a 1px `focus-ring` line runs along the whole gap. A pane stops at `min`: dragging never collapses it.
- Sizes are rounded to whole pixels, so content never lands on half a pixel.
- Keys on the handle: arrows move by 16px, with `Shift` by 64px, `Home` / `End` go to `min` / `max`, `Enter` or a double click resets to `defaultSize`. It is a `role="separator"` with the current value.
- Persist the size per layout; the component does not.
- Defaults: `min` 160, `max` 640, `defaultSize` 320. Never let a pane shrink below 160px: collapse it from the `ToolStripe` instead.
- Not used below `bp-phone`: panes become separate screens.
- Rider resizes islands by their gap in the same way; the hover grip is an addition.

Markup: `div.ah-split(.ah-split--column) > div.ah-split__pane.ah-split__pane--first + div.ah-split__handle(.ah-split__handle--dragging)[role=separator] + div.ah-split__pane.ah-split__pane--second`.

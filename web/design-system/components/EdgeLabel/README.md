# EdgeLabel

The label of a connection, on a plate so the line never crosses the text; `Diagram` draws the edges themselves and places the labels.

**You provide:** to `EdgeLabel`: the text as children, `mono`, `icon`, `diff`, `selected`, `dimmed`, and `x` / `y` (the center point) for absolute placement. To `Diagram`: `width`, `height`, `nodes` (node props with `id`, `x`, `y`), `groups`, `edges` (`{ from, to, label?, icon?, state?, category?, mono?, diff?, head?, points?, labelAt? }`), `selectedId` / `onSelect` or `defaultSelectedId`, `onOpen`, `nav`, and a `label`.

- The plate is 20px tall, `radius-xs`, filled with `diagram-plate` (the canvas color), text `small` in `text-secondary`. It is centered on the edge by measuring, on whole pixels and without a CSS transform, so the text stays crisp.
- Edges are 1px orthogonal lines in `diagram-stroke` with a filled arrowhead, drawn on the half-pixel grid so they render as one sharp pixel. Solid = built, dashed (4 on, 3 off) = planned.
- Selected edges are 2px `diagram-stroke-selected`; dimmed ones are `diagram-stroke-dimmed`. `Diagram` does this for you: selecting a node highlights its edges and neighbors and dims the rest (`focusSelection`).
- An edge may take a `category` color; then it must match the swatch of the node that owns the relation and appear in the `Legend`.
- Labels are verbs or protocol names in lowercase: "reads", "dispatch"; `mono` for routes and topics (`POST /tasks`).
- Not every edge needs a label. Label what is not obvious from the two node names.
- The canvas is `diagram-canvas` (the island color) with a 24px dot grid in `diagram-grid`; pass `grid={false}` to hide it.
- `Diagram` routes simple elbows and does not avoid obstacles: lay nodes out in columns and rows. When the picture has more than a few edges, route them yourself: an edge with `points` (an orthogonal polyline in canvas pixels, whole numbers) is drawn as given, its head follows the last run, and its label sits at `labelAt` or in the middle of the longest run. The rules a graph in columns follows are in the README under "Graph explorer".
- An edge label may carry a 12px `icon` before the word: where the edge came from (`user` added by hand, `commit` from a commit). The icon repeats in the `Legend`.
- `diff` on an edge (`added`, `removed`, `changed`) draws it in the diff color, a removed one dotted as well, and puts `+`, `-` or `~` in front of its label. A selected edge keeps the selection color: the selection is the stronger statement.
- An edge with `points` needs no node at its ends: it may start or end on the frame of a `DiagramGroup`, which is how a link between two groups is drawn. `head: false` leaves the arrowhead out, for a run that shares its head with another run of the same bus.
- Paint order: edges, then groups, then labels, then nodes. A group has no fill, so a line still shows through it, but the title plate of a group covers a line that passes under it.
- `onOpen(id)` changes what a click means: the first click selects, a click on the selected node acts (opens it, or makes it the focus). Without it a second click clears the selection.
- A node with `entity` (`{ columns, maxRows?, count?, icon? }`) is drawn as an `EntityTable` at the node's `x`, `y` and `width` (240 by default), with its `title` as the name and its `state`, `tag`, `end`, `tooltip` and `flags`; give it its `height` (30 + 24 x rows), which `nav` and the router need. Selection, dimming, `onOpen` and the arrow keys work as for any node.
- `nav` makes the diagram one tab stop: arrows move the selection to the nearest node in that direction (distance along the arrow plus twice the distance across), keyboard focus follows, `Enter` calls `onOpen`.
- `focusSelection={false}` when the selection must not dim the rest: a graph explorer dims by its own rule and passes `dimmed` per edge.

Markup: `span.ah-edge-label(.ah-edge-label--abs|--selected|--dimmed)`; `div.ah-diagram[role=group] > div.ah-group... + svg.ah-diagram__edges > g > path.ah-edge(.ah-edge--planned|--selected|--dimmed|--added|--removed|--changed) + polygon.ah-edge-head` `+ span.ah-edge-label... + button.ah-node...`.

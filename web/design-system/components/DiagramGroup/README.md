# DiagramGroup

A titled frame around related nodes: a bounded context, a device, a pipeline stage.

**You provide:** `title`, optional `icon` and `count`, `state` (`planned` makes it dashed), `dimmed`, `titleWidth`, `x` / `y` / `width` / `height`, and nodes as children when not placed absolutely.

- A 1px `diagram-stroke` outline with `radius-lg` and no fill: the canvas shows through, so nesting does not stack tints.
- The title sits on the top edge, `space-12` from the left, on a `diagram-plate` (the canvas color) so the line does not run through the text. It is 20px tall, `small` semibold in `text-secondary`, with an optional 12px icon and a mono count.
- Leave `space-24` between the frame and its nodes and at least `space-24` between frames.
- Dashed frame = the whole group is planned. A built group may contain planned nodes, not the other way round.
- Nest at most two levels. If a third seems necessary, split the diagram.
- Groups are not interactive; selection belongs to nodes and edges. When a selection is active, groups without a selected or neighboring node are `dimmed`.
- `titleWidth` cuts the title at the end to that width, the count is never cut, and the full title with its count is the tooltip: for a frame whose edges need the room on the title side. Keep the plate at least 72px.
- Announced as `role="group"` with the title (and "planned").

Markup: `div.ah-group(.ah-group--abs)(.ah-group--planned)(.ah-group--dimmed)[role=group] > span.ah-group__title(.ah-group__title--cut) > svg + (text | span.ah-group__name) + span.ah-mono` `+ children`.

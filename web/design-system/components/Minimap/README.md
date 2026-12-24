# Minimap

A small overview of a large canvas with a rectangle for the visible part; click or drag it to move the view.

**You provide:** `world` (`{ width, height }` of the canvas), `viewport` (`{ x, y, width, height }` in canvas px), `nodes` (`{ x, y, width?, height?, selected? }`), `onMove({ x, y })` and `width` of the minimap (160 by default; the height follows the aspect ratio).

- A `diagram-node` plate with a 1px `border-subtle` and `radius-sm`. Nodes are solid `diagram-stroke` rectangles (at least 2px), the selected one in `diagram-stroke-selected`. No labels, groups or edges.
- The viewport is a 1px `diagram-stroke-selected` outline with a half-transparent `selection` fill, drawn on the half-pixel grid.
- Show it only when the canvas is larger than the view; hide it when everything fits.
- Bottom right corner of the canvas, `space-12` from the edges, above the `ZoomControls` or to their left.
- It is one button: click or drag centers the view on the pointer; arrow keys move the view by a tenth of the canvas. The accessible name says so.
- Positions are rounded to whole pixels.

Markup: `button.ah-minimap > svg > rect.ah-minimap__node(.ah-minimap__node--selected) + rect.ah-minimap__view`.

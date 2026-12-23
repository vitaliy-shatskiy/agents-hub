# ZoomControls

Zoom out, the current zoom, zoom in and fit, as one compact segmented control on a canvas.

**You provide:** `zoom` / `onZoom(value)` (1 = 100%), `min` (0.25), `max` (2), `step` (0.25), `onFit` to show the fit button, and `column` for a vertical layout. For semantic zoom instead: `levels` (`[{ id, label, title? }]`), `level` and `onLevel(id)`.

- Buttons are 26px inside a 1px `border` frame (28px outside, the control height) with `radius-sm` on `diagram-node`, separated by `border-subtle` lines. Icons are 16px: `remove`, `add`, `fullscreen`.
- The middle button shows the percentage in mono with tabular digits and resets to 100% on click. Its width is fixed (48px) so the control does not jump.
- Out and in disable at `min` and `max` (`icon-disabled`).
- Place it bottom right on the canvas, `space-12` from the edges; `column` when it stands next to a `Minimap`.
- Keys: the control has none of its own. `Ctrl` + wheel over the canvas zooms by one step and `F` fits. `Ctrl` + `+`, `Ctrl` + `-` and `Ctrl` + `0` are left to the browser: they are the page zoom, which someone who needs larger text relies on. `+` and `-` belong to the view: the depth on the Graph explorer, the levels with `levels` (on the Atlas nothing else uses them).
- When zoomed, keep text at whole-pixel sizes: prefer the steps 50, 75, 100, 125, 150, 200 and never scale below 11px text; under that, hide labels instead.
- With `levels` the control steps through named levels of detail ("Far", "Middle", "Near"), not percentages: the picture is laid out again for each level and nothing is scaled, so text keeps its size at every level. The middle cell is a 64px status label in the sans font, not a button; out and in name the level they lead to ("Zoom in: Near") and disable at the two ends; Fit goes to the widest level that fits. Bind `+` and `-` where the view has no other use for them.
- Not on the phone: the buttons are 26px. There the level of detail is a `SegmentedControl size="touch"` ("Far", "Middle", "Near") in the row under the header.
- Each button has a name ("Zoom in"); the value button announces the current zoom.

Markup: `div.ah-zoom(.ah-zoom--column)[role=group] > button.ah-zoom__btn + button.ah-zoom__btn.ah-zoom__value + button.ah-zoom__btn`; with `levels` the value is `span.ah-zoom__level[role=status]`.

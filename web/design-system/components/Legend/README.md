# Legend

The key to a diagram or chart: what each color, line style and state means.

**You provide:** `title`, `items` and `row` for a horizontal layout. Item kinds: `swatch` (default, `viz: 1..8`), `line` (`state: 'planned' | 'selected' | 'dimmed'`, or `viz`; `arrow: true` for a line with an arrowhead), `box` (`state: 'planned' | 'hover' | 'selected' | 'dimmed'`), `heat` (the five-step scale), `icon` (`icon` name, optional `color`). Each has a `label`.

- A legend is mandatory whenever a diagram uses category colors, dashed lines or the heat scale. Color is never the only carrier, so every swatch has its word next to it.
- Items are 20px rows: a 24px key column, `space-8`, then the label in `small`. Keys are drawn with the same tokens as the marks they explain (same dash pattern, same 2px selected stroke).
- Category order is fixed: `viz-1` blue, `viz-2` red, `viz-3` violet, `viz-4` green, `viz-5` teal, `viz-6` orange, `viz-7` magenta, `viz-8` gold. Assign slots to entities in this order and keep the assignment when a filter hides some of them.
- The eight colors were checked under simulated color-vision deficiencies. Neighbors in the order are clearly apart in both themes; across all 28 pairs the dark theme has one pair just under the comfortable threshold. So labels (legend, node titles, direct labels) are required, not optional.
- More than eight categories: fold the rest into "Other" or split the diagram. Never generate a ninth color.
- An `icon` key takes a `color` (a token) when the mark it explains is drawn in that color: the four status icons of a live task overlay. The word next to it still names it.
- The heat key shows the scale from low to high as one strip with a `diagram-stroke` outline, because its two low steps are close to the surface; write the range in the label ("0 to 40 runs").
- Place it in a corner of the canvas on a `diagram-node` plate with a `border-subtle` outline, or in the island footer as a `row`.

Markup: `div.ah-legend(.ah-legend--row)[role=list] > span.ah-legend__title + span.ah-legend__item[role=listitem] > span.ah-legend__key > span.ah-legend__swatch|__line(.ah-legend__line--arrow)|__box|__heat` `+ label`.

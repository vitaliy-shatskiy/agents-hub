# ProjectBadge

A project wherever it is named: an 8px square in the project's color, then its key in mono or its name. `WorkMarker` is its companion for the work organisation.

**You provide:** `color` (the project's slot, 1 to 8), `code` (the key, `DM`) and / or `name`; `short` to show only the key when both are given (the name goes to the tooltip); `work` to append the Work marker; `unconfirmed` and `by` (who created it, when) for a project the owner has not confirmed.

- A project owns one color slot, `project-1` to `project-8`, the hues of the categorical palette in the same order. Assign slots in the order projects are confirmed and never recycle one; the ninth project and later share slot 8 until a slot frees up, which is why the key always stands next to the square.
- `unconfirmed`: a project an agent created that the owner has not confirmed has no slot. The square is hollow (`border-contrast` inside, no fill), the word "unconfirmed" follows the name where the name is shown, and the short form says it to screen readers; the tooltip says who created it and when. A toolbar with it in scope is not tinted.
- The square is a mark, never the only signal: the key or the name is always printed. Do not color the text.
- Where: the key in table rows, editor tabs (`TabBar` `project` + `code`), links and search results; the name in the tree and the project switcher.
- Toolbar tint: while one project is the scope, the left section of the main toolbar (menu button and project switcher) takes `project-tint-1` to `project-tint-8`: put `ah-tint ah-project-{n}` on that section. "All projects" has no tint. The purple tint is measured from Rider (`#312d3d`); the other seven are the same lightness and chroma at each project hue. `text`, `text-secondary` and `icon` keep their contrast on every tint.
- Contrast of the square: 3:1 or better on `bg-island` in both themes for every slot. On its own tint the fill alone is lower for some hues (2.4:1 at the weakest), so inside `.ah-tint.ah-project-{n}` the square gets a 1px inner edge in `text-secondary`, which is 4.4:1 or better on every tint in both themes.
- `WorkMarker` is a 20px neutral chip with the `briefcase` icon and the word "Work". Every record of the work organisation carries it: rows, tabs, cards, the inspector, search results. It is neutral on purpose (`org-work` on `org-work-bg`): the glyph and the word carry the meaning. Personal records carry nothing.

Markup: `span.ah-project > span.ah-swatch.ah-project-{n} + span.ah-project__code + span.ah-project__name + span.ah-chip.ah-work`; work marker `span.ah-chip.ah-work > svg + span`; tint `.ah-tint.ah-project-{n}`.

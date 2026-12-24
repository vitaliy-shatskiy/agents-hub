# TooltipLayer

One per page: the tooltip of anything with a title, and the whole text of anything cut by an ellipsis or a line clamp.

**You provide:** nothing; mount it once inside the themed root. `demo` (a selector) shows one tooltip at once, for docs and still frames.

- It reads `title` (or `data-tip`) on the element under the pointer or its ancestors; with none, an element cut by `text-overflow: ellipsis` or `-webkit-line-clamp` shows its own text, at most 400 characters and then an ellipsis. `data-tip=""` opts an element out.
- In after 400ms of rest, or 400ms after keyboard focus (`:focus-visible`); at once while another tooltip closed less than 300ms ago; out 100ms after the pointer leaves the element and the tooltip. The pointer may move onto the tooltip; `Esc`, a click, a scroll close it (WCAG 1.4.13).
- While it shows, the element's `title` moves to `data-tip`, so the browser's own tooltip never doubles it, and comes back when it closes.
- 12px/16px `text-on-tooltip` on `bg-tooltip`, padding 5px 8px, `radius-md`, `shadow-popup`, at most 320px wide, wrapping on spaces, anywhere inside a long path, and at line breaks of the title. 6px under the element, its left edge on the element's; above it when there is no room below; 8px inside the window.

Markup: `div.ah-tip-layer > div.ah-tooltip-pop[role=tooltip][data-place]`.

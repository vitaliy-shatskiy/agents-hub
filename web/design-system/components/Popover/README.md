# Popover

A small panel under a toolbar item: details to read, not choices to pick.

**You provide:** `trigger`, a function that gets `{ onClick, 'aria-haspopup', 'aria-expanded', 'aria-controls', open }` and returns the button; the body as children; optional `title` with `icon`, `open` / `onOpenChange` (or `defaultOpen`), `align` (`end` lines it up with the trigger's right edge), `width` (280px by default, 360 at most), `label`.

- `bg-popup`, 1px `border-menu`, `radius-lg`, `shadow-toast`, 12px padding, 6px under the trigger. The title in semibold with its icon; then short paragraphs and a `dl` (label in `text-secondary`, value in `text`, dates and times in mono); a closing remark in `text-secondary` (`p.ah-popover__note`).
- A click on the trigger opens and closes it; `Esc` and a click outside close it. Focus moves into the panel when it opens (`role="dialog"`, not modal) and back to the trigger when it closes. An open trigger carries a 1px inset `focus-ring` ring.
- Nothing in it changes anything: a panel with a toggle is a menu or a `Dialog`.
- Hover never opens it. The trigger's hover text is a `Tooltip`, hidden while the panel is open.

Markup: `span.ah-popover-anchor(.ah-popover-anchor--end) > {trigger}[aria-haspopup=dialog][aria-expanded] + div.ah-popover[role=dialog][tabindex=-1] > div.ah-popover__title > svg.ah-icon + span; div.ah-popover__body`.

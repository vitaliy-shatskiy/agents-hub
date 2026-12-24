# Breadcrumb

The path to the current record as a row of 24px segments separated by 12px chevrons, like Rider's navigation bar.

**You provide:** `items` (`{ id, label, icon?, mono? }`) from the root to the current page, `onSelect(id)` and a `label` for the landmark.

- Every segment but the last is a button; the last is plain text in `text` semibold with `aria-current="page"`. Weight, not color, marks where you are.
- Box math: 24px = 4 + 16px text + 4; inset `space-4`; a 16px icon with `space-4` to the label; a 12px `chevron-right` between segments with `space-2` on both sides.
- Segments are `text-secondary` and turn `text` on `bg-hover`. A segment longer than 240px truncates with an ellipsis; the last one never does in an inspector.
- Use `mono` for ids, branches and file names.
- Place it at the top of an island body or in a `ToolWindow` header after the title. One breadcrumb per island.
- Keep it to five segments. For deeper paths collapse the middle into one "..." segment that opens a `DropdownMenu`.
- Phone: show only the parent segment as a back button.

Markup: `nav[aria-label] > ol.ah-crumbs > li > svg.ah-crumbs__sep + button|span.ah-crumbs__item(.ah-mono)[aria-current]`.

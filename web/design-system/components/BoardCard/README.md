# BoardCard

One task on the `Board`. Use it through `Board`; on its own only where a card must appear outside a column (a drag copy, a legend).

**You provide:** `id`, `code` (defaults to `id`), `project` (1 to 8), `work`, `title`, `priority`, `waiting`, `blockedBy` (the blocker ids as text: "DM-139, DM-142"), `selected`, `active`, `dragging`, `pulse` (as on `DataTable` rows), `moved` (the column it moved to: draws the placeholder), `left` (the task stopped matching the query but the board keeps the card in place: it is not one of the column's total, so "Show more (n left)" does not count it), `unconfirmed`, `onSelect()`, `onOpen()` (also draws the Open button at the end of the first line, after the priority, on hover and focus).

- Three rows at most: id and priority (20px, one line: a Work chip or a long key cuts the key at its end, the priority and the Open button keep their size); title, one or two 16px lines; the stop line (20px) only when the task waits for the owner or is blocked. A card is 50 to 90px tall, 6px and 8px of padding.
- The title is the card's button and stretches over the whole card, so the whole card is one click target and one tab stop.
- "Waiting for you" is the same amber chip as in the inbox panel. "blocked by" is `task-blocked` text with a lock; two ids wrap to a second line.
- States: default, hover, selected (active pane), selected (another pane), dragging (40%), ghost (the copy under the pointer, on `bg-popup` with the popup shadow).
- A card that changed from outside pulses like a table row. A card that moved to another column leaves `moved`: a dashed outline of the same height in the old column with "DM-139 -> In progress" on one line (the column name is cut at the end), so the cards under it do not move; it goes on the next refresh.
- `left`: id, title and the blocked line in `text-secondary`, its icons in `icon-muted`; the project square, the priority and the "Waiting for you" chip keep their colours, because they still say what the task is. It selects, opens and pulses like any card and says ", no longer matches the filter" to screen readers; the note under it is the `Board`'s (`noteFor`). A `moved` placeholder is never `left`.

Markup: `article.ah-bcard(.ah-bcard--selected, --active, --dragging, --ghost, --pulse, --peak, --trace, --moved, --left)[data-card][aria-current] > div.ah-bcard__meta > span.ah-project, span.ah-priority`; `h4.ah-bcard__head > button.ah-bcard__title`; `div.ah-bcard__foot > span.ah-chip, span.ah-bcard__blocked`.

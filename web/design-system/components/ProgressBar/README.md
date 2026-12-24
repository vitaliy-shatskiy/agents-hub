# ProgressBar

A 4px bar for work with a known or unknown end, always with a label that says the same thing in words.

**You provide:** `value` from 0 to 1 (omit it for indeterminate), `label` (what is running) and `valueText` (defaults to the percentage; prefer "step 4 of 9" or "128 of 512 files").

- 4px high (`size-progress`), fully rounded, `accent` fill on a `bg-raised` track (`bg-island` inside the status bar). The shape follows Rider's inline progress indicator; it was not in the screenshots, so the numbers are not measured.
- The label row sits `space-4` above the bar: the label in `body` `text`, the value right-aligned in mono `text-secondary`. The bar is never shown without words.
- Determinate whenever a total is known, even a rough one. Indeterminate (a sliding 40% segment) only while the total is unknown; with reduced motion it is a static segment.
- The fill is always `accent`. A failed or finished step is reported by a `Chip` or a `Toast`, not by a red or green bar.
- For a cell in a table use the `StatusBar` inline variant width (96px) and put the number in the next column.
- Loading a whole pane is a `Skeleton`, not a progress bar.
- `role="progressbar"` with `aria-valuenow` and `aria-valuetext` taken from the visible text.

Markup: `div.ah-progress(.ah-progress--indeterminate) > div.ah-progress__head > span + span.ah-progress__value` `+ div.ah-progress__track[role=progressbar] > div.ah-progress__fill`.

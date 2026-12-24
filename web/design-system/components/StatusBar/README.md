# StatusBar

The 24px strip under the islands: what needs attention on the left, context on the right, and nothing at all while everything is healthy.

**You provide:** `left` and `right` arrays of `{ icon?, label?, tone?, mono?, title?, progress?, onClick? }`.

- Sits on `bg-window`, full width, text in `body` (12px, as in Rider) and `text-secondary`. Not an island, no border.
- Box math: 24px = 4 + 16px line + 4; items are 20px hit boxes; icons are the native 12px drawings.
- Quiet when healthy. A healthy service is not announced: no "Hub awake", "Connected", "Offline queue 0" or "Workers awake 2 of 3". Keep at most one neutral item ("Backup 06.10.2026 03:00, verified"). An item appears only while its condition is true, with a tone, an icon and words: "Backup overdue" (`warning`), "Hub asleep" (`warning`), "3 writes queued" (`info`), "Disconnected" (`error`). The same rule holds for the toolbar's status indicator.
- Every item with a `tone` has an icon and words: "2 waiting for owner", not a colored number. `tone` colors the icon only.
- Numbers, durations, branches and memory are `mono`.
- `progress` (0 to 1) draws a 96px, 4px-high bar next to its label; the label carries the same information in words ("step 4 of 9"). Same track and fill as `ProgressBar`.
- An item with `onClick` is a button and opens the tool window it summarizes. Items without it are plain text.
- When the bar is too narrow the left group clips; put what must survive on the right.
- Not rendered below `bp-phone`. The phone shows the same facts at the top of the first island.

Markup: `footer.ah-statusbar > div.ah-statusbar__group(.ah-statusbar__group--right) > span|button.ah-statusbar__item(--mono)(--info|--success|--warning|--error)`; `span.ah-progress.ah-progress--inline > span.ah-progress__track > span.ah-progress__fill`.

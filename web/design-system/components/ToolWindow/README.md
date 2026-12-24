# ToolWindow

An island: the rounded `bg-island` panel with a 40px header that every pane of the app lives in.

**You provide:** `title`, optional `count`, `tabs` (a `TabBar`), `actions` (icon buttons), `footer`, and the body as children; optional `icon` with a `tone` in front of the title; `collapsible` with `collapsed` / `onCollapsedChange` (or `defaultCollapsed`) and a `summary` line for the collapsed state. Set `ruled` when the body is code or a log and needs a line under the header. On the phone: `touch`, and `onBack` (with `backLabel`) on a view that was pushed.

- Lay islands out on `bg-window` with `gap-island` (5px) between them and to the window edge. Never nest an island in an island, never give one a border or a shadow: the step from `bg-window` to `bg-island` is the edge. Use `SplitPane` when the gap must be draggable.
- Corners are `radius-xl`. The body scrolls; the header and footer do not.
- Header box math: 40px = 6 + 28px control + 6; left inset `space-12`, right inset `space-6`.
- Title is `heading` (12px semibold), sentence case, one or two words: "Tasks", "Run log".
- Header actions are ghost icon buttons, at most four, the rarest behind a "More actions" `DropdownMenu`. The last one hides the tool window.
- The `ruled` line and the footer line use `border-divider`: in Rider structural dividers are the window color showing through, not a lighter hairline.
- Rows inside start `space-12` from the island edge.
- The main island of a screen may have no `title`: its header then holds only the editor `TabBar`; give it a `label`. `stack` turns the body into a column that does not scroll, for a fixed filter bar above a table that scrolls on its own.
- `collapsible` adds a chevron button in front of the title. A collapsed island is its 40px header only: title, count and `summary` ("Nothing is waiting"); tabs, actions, body and footer are gone. Collapse and expand are instant, no animation. Inside a `SplitPane` pass the same state to its `collapsed` prop so the other pane takes the room.
- `tone="warning"` or `"error"` colors the header icon and the count badge; use it only for a pane that asks for the owner's attention.
- Hosts that can only write markup fill the parts with children marked `data-slot="tabs"`, `data-slot="actions"` and `data-slot="footer"`; in React use the props.
- `.ah-fill` on an island makes it take the free space of a flex parent.
- Nothing to show: put an `EmptyState` in the body. Loading: a `Skeleton`.
- On the phone an island is the whole screen between the app bar and the `BottomTabBar`. `touch` gives it a 48px header with the title in `title` (16 / 22, semibold), cut with an ellipsis. `onBack` puts a 44px back button in front of the title: the view was pushed on a stack and Back pops it. At most one action stands at the right of the header, a 44px ghost button with a label ("Graph", pressed while the picture is shown); everything else belongs to the view's own rows under the header.
- `collapsible`: a click anywhere on the header row toggles the island (a button, a tab or a field in the header keeps its own click). The row has `bg-hover` on hover and `bg-active` while pressed; the chevron button is the keyboard control and carries `aria-expanded`.

Markup: `section.ah-island(.ah-island--collapsed)(.ah-island--touch)(.ah-island--back) > header.ah-island__header(.ah-island__header--ruled) > button.ah-btn (back), button.ah-island__toggle[aria-expanded], span.ah-island__icon(--warning|--error|--info|--success), h2.ah-island__title, span.ah-island__summary, .ah-island__tabs, .ah-island__actions`; `div.ah-island__body`; `footer.ah-island__footer`.

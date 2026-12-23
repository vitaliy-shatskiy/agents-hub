# CommandPalette

The `Ctrl+K` overlay: one search field over grouped results (tasks, commands, places), fully driven from the keyboard.

**You provide:** `groups` (`{ title, items: [{ id, icon?, label, hint?, kbd?, mono? }] }`), `onRun(item)`, `onClose()`, and optionally `query` / `onQuery(text)` to filter yourself (without `onQuery` it filters by label). `open={false}` unmounts it.

- Every action in the app is reachable here. If a button exists, a palette command exists with the same words.
- A popup, so it uses Rider's popup surface: `bg-popup` with a 1px `border-menu`, `radius-lg`, `shadow-popup`, over `bg-scrim`. Max 640px wide.
- Box math: input row 40px, result rows 28px = 6 + 16px icon + 6, footer 28px.
- The selected row uses `selection`; rows show an icon, the label, then a mono `hint` (an id) or the command's `kbd` on the right.
- Group order: recent or matching records first, then commands, then navigation. At most seven rows per group before scrolling.
- Keys: typing filters, `Up` / `Down` move (wrapping), `Enter` runs, `Esc` calls `onClose` (return focus to where it was there). Pass `autoFocus`; focus stays in the input and rows are announced through `aria-activedescendant`.
- The footer is a `ShortcutHints` row. Keep it on desktop; it is hidden below `bp-phone`.
- Phone: pinned to the top with `space-8` margins, rows `size-touch` (48px) tall with 16px text. Open it from a search button in the island header.

Markup: `div.ah-layer.ah-palette-layer(.ah-layer--inline) > div.ah-scrim + div.ah-palette[role=dialog] > .ah-palette__input > input.ah-palette__el[role=combobox]`; `.ah-palette__list[role=listbox] > .ah-palette__group + .ah-palette__item[role=option][aria-selected] > .ah-palette__label + .ah-palette__end > .ah-palette__hint`; `.ah-palette__footer > .ah-hints`.

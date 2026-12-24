# Badge

A 16px counter, a "New" pill or an unread dot attached to a label, tab or icon; `Kbd` shows a keyboard shortcut in the same size.

**You provide:** the count as children, an optional `tone` (`neutral`, `warning`, `error`) and a `label` that says what is counted ("2 warnings"). `variant="new"` renders the pill, `variant="dot"` the unread dot (pass `label`).

- Box math: 16px = 1 + 14px line + 1; min width 16px, inset `space-4`.
- Counts are mono `data-caption` on `bg-chip`. Cap at "99+".
- A toned count needs its noun next to it or in `label`: "Warnings 2", not a bare yellow 2.
- `new` uses `accent-badge` with `text-on-badge` and `radius-pill`, as in Rider. Use it on at most one item per view and remove it after the first use.
- `dot` is 8px `accent-badge`. It always changes the accessible name of what it sits on.
- `Kbd`: pass keys separated by spaces (`"Ctrl K"`) and each becomes its own 16px cap. Show shortcuts in buttons, menus, palette rows and tooltips; a row of them is `ShortcutHints`.

Markup: `span.ah-badge(.ah-badge--warning|--error|--new|--dot)`; `kbd.ah-kbd`, grouped in `span.ah-keys`.

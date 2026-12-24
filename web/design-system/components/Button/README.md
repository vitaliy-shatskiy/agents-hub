# Button

A 28px action: outlined by default, filled blue for the one primary action, ghost for toolbars and icon-only.

**You provide:** the label as children, `variant` (`default`, `primary`, `ghost`, `danger`), optional `icon`, `iconEnd`, `kbd`, `size` (`sm` 24px, `touch` 48px), `disabled`, `locked` (the reason, a sentence) with `onLockedClick`. For an icon-only button set `iconOnly` and `label` (the accessible name and tooltip).

- Box math: 28px = 1 + 5 + 16 + 5 + 1 for the text line and the 16px icon alike; side inset 14px (ghost `space-8`); icon to label `space-4`. `sm` is 24px = 1 + 3 + 16 + 3 + 1. Icon-only is a 28px (or 24px) square. `touch` is 48px = 1 + 12 + 22 + 12 + 1 with 16px text; an icon-only touch button is a 44px square (`size-touch-icon`) with a native 20px icon.
- One `primary` per surface (dialog, inspector, sheet). It uses `accent-fill` with a semibold `text-on-accent` label; hover adds a lighter inner edge and keeps the fill, so the label stays at 4.5:1.
- `default` is a 1px `border` outline on the island, as Rider's Cancel. `ghost` has no outline and is the only variant used in headers and toolbars.
- `danger` is outlined in `error` with an `error-text` label and always carries an icon; it never gets a red fill.
- Labels are verb first, sentence case, no period: "Run task", "Stop run", "Copy id".
- Show the shortcut in `kbd` when the action has one. `iconEnd="chevron-down"` marks a button that opens a menu (`DropdownMenu` does this for you).
- Toggles are ghost buttons with `aria-pressed`; pressed is the `bg-chip` fill.
- Disabled buttons keep their place and use `text-disabled`; wrap them in a `Tooltip` that says why.
- `locked` is a write this session may never make (a read-only session). The button keeps its place, size and tab stop and looks disabled (`.ah-btn--locked`: `text-disabled`, `icon-disabled`, `border-subtle`, no hover); `aria-disabled="true"`, the reason is its tooltip (after the label: "New task - Read-only session: an agent can look, not change.") and its `aria-description`. A click calls `onLockedClick` (the screen shows one info `Toast`) and nothing else. `disabled` is for what cannot be done now, for a reason the screen shows; `locked` for what this session may not do at all.
- Dialog footers: buttons are at least 72px wide, `space-12` apart, in a right-aligned group with the primary first, as in Rider.
- Phone: `size="touch"` for anything in a sheet or a form; pair two as equal halves.

Markup: `button.ah-btn(.ah-btn--primary|--ghost|--danger)(.ah-btn--icon)(.ah-btn--sm|--touch)(.ah-btn--block)(.ah-btn--locked)[aria-disabled] > svg.ah-icon + span.ah-btn__label + kbd.ah-kbd + svg.ah-icon`.

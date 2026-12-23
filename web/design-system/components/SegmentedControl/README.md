# SegmentedControl

One of two to five exclusive choices, all visible in a single 28px control: the organisation filter (All, Personal, Work), list or board, a grouping.

**You provide:** `options` (strings, or `{ id, label?, icon?, title?, count?, disabled? }`), `value` / `onChange(id)` (or `defaultValue`) and a `label` naming the group. `size="touch"` on the phone, `block` to fill the width.

- It is a radio group, not a row of buttons: exactly one segment is chosen at any time. For on/off use a `Checkbox`, for more than five options a `Select`, for views of a pane a `TabBar`.
- Dim by default: segments are `text-secondary` with no fill. Hover is `bg-hover` with `text`. The chosen segment is `selection` with `text`, plus `aria-checked`; the fill, not the text color, is the cue.
- Box math: 28px = 2 + 24px segment + 2, drawn with a 1px inset `border` ring; a segment is 4 + 16 + 4 for the text line and the icon alike, 10px side padding, `space-2` between segments, `radius-md` outside and `radius-sm` inside.
- Labels are one word each, sentence case. An icon-only segment needs `title`: it becomes the tooltip and the accessible name.
- A `count` is a `Badge` after the label. A `disabled` option stays visible in `text-disabled`.
- Keys: one tab stop; arrows move and choose, as in a native radio group.
- Phone: `size="touch"` makes it 48px with 44px segments and 16px text.
- Not from the screenshots: Rider has no segmented control in the captured screens; built from the system's own boxes.

Markup: `div.ah-seg(.ah-seg--touch)(.ah-seg--block)[role=radiogroup] > button.ah-seg__item[role=radio][aria-checked] > svg + span + span.ah-badge`.

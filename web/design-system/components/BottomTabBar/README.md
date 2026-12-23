# BottomTabBar

Phone only: the 56px bar at the bottom of the screen that replaces the tool stripe, with an icon and an 11px label per section.

**You provide:** `items` (`{ id, icon, label, badge? }`), `active`, `onSelect(id)`. Set `fixed` to pin it to the viewport.

- Three to five items, the same ones and the same order as the top of the `ToolStripe`. Everything else goes under "More".
- Sits on `bg-window` with a `border-subtle` top hairline. Height is `size-tabbar` plus the safe-area inset. Box math: 56px = 5 + 30px icon pill + 2 + 14px label + 5; the pill is 48 x 30 with a native 20px icon.
- The current section is marked by a `bg-active` pill behind its icon, a brighter icon and label, and `aria-current="page"`. The pill, not the color, is the cue.
- Labels are always visible, one word, `caption` size. No icon-only tab bar.
- `badge: 2` shows a count, `badge: true` an unread dot; both extend the accessible name.
- Each item is the full 56px tall, well above the 44px minimum, and shares the width equally.
- Never shown together with the `ToolStripe` or the `StatusBar`.
- The bar at the top of the phone is not a component but three existing ones in `header.ah-appbar` (56px): `button.ah-appbar__project` (a `ProjectBadge` with the code, the name, a chevron; opens the project sheet; the name is cut with an ellipsis when it does not fit, and a work project shows its code and the work marker without the name, because at 393px the bar cannot hold both; the full name is the button's accessible name), then in `.ah-appbar__end` the org `SegmentedControl size="touch"` and the 44px menu button (`button.ah-appbar__menu`: the `more-options` glyph with the hub status dot on its corner, `span.ah-dot`, `--warning`, `--error`, `--off`; its name is "Menu" plus the hub state in words). The menu is a sheet: the hub state and address, then "Theme" as a `SegmentedControl size="touch" block` with System, Light, Dark (`AgentsHub.theme.options`) and one line that says what System resolves to now. The whole screen is `div.ah-phone`: app bar, one `ToolWindow touch`, tab bar; sheets are `inline` inside it.
- This component has no Rider source: it is an addition for the phone, drawn with the same tokens.

Markup: `nav.ah-tabbar(.ah-tabbar--fixed) > button.ah-tabbar__item[aria-current] > span.ah-tabbar__icon > svg + span.ah-badge` `+ span.ah-tabbar__label`.

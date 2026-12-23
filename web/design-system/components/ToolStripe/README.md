# ToolStripe

The 40px icon rail on the left edge of the window: one button per tool window, like Rider's tool window bar.

**You provide:** `items` and `bottomItems` (`{ id, icon, label, kbd?, badge?, soon?, menu?, open? }`, or `{ separator: true }`), `active` (one id, or a list when several tool windows are open), `focused` (the id whose tool window holds keyboard focus) and `onSelect(id)`. `label` is required: it is the button's accessible name and tooltip.

- Sits on `bg-window`, never on an island. Box math: 40px rail = 5 + 30 + 5; button 30px = 5 + 20px icon + 5; pitch 40px (30 + 10 gap); `radius-md`.
- Icons are the set's native 20px drawings. Never scale a 16px icon up to 20.
- Open tool window: `bg-active` fill, icon in `icon` instead of `icon-muted`, `aria-pressed="true"`. When that tool window also has keyboard focus (`focused`), the fill is `accent-fill` with a white icon, as measured in Rider. The fill, not the icon color, is the cue.
- Several buttons can be pressed at once: one tool window on the left, one on the right, one at the bottom. `active` takes the list; only the one in `focused` is blue.
- `soon: true` keeps a place for a screen that is not built yet: the icon is drawn in `icon-disabled`, the tooltip and the accessible name say "coming later", the button is `aria-disabled` and does nothing. Use it so the stripe does not reshuffle when the screen ships.
- `menu: true` marks a button that opens a menu instead of a tool window: it is never pressed, it carries `aria-haspopup="menu"` and `aria-expanded` from `open`, and takes the `bg-active` fill while the menu is open. On the Settings screen the site marks it as the current place, which this component does not do: `aria-current="page"` and the `accent-fill` with the `text-on-accent` icon, still never `aria-pressed`. Settings is the one such button: its menu is a `ContextMenu` anchored by `bottom` next to the gear, with the group "Theme" (System, Light, Dark as radio items, from `AgentsHub.theme.menuItems(choice)`) and "Settings..." under a separator. The theme switch lives there and nowhere in the toolbar.
- Navigation goes on top, global things (inbox, settings) at the bottom. Keep it to 8 buttons or fewer; the rest belongs in the command palette.
- Bind `Alt+1` to `Alt+9` to the top items in order and show the binding in `kbd`; it lands in the tooltip.
- `badge: true` draws an unread dot, `badge: 3` adds the count to the accessible name. The dot never appears without that name change.
- Below `bp-phone` do not render the stripe: use `BottomTabBar` with the same items.

Markup: `nav.ah-stripe > button.ah-stripe__btn(.ah-stripe__btn--focused)(.ah-stripe__btn--soon)[data-stripe][aria-pressed|aria-disabled|aria-haspopup+aria-expanded]`, `span.ah-stripe__sep`, `span.ah-stripe__spacer`, `span.ah-stripe__dot`.

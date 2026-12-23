# ContextMenu

The right-click menu for a row, a node or a tab, positioned at the pointer.

**You provide:** `x`, `y` (viewport px; or `bottom` instead of `y` for a menu that grows upward from the foot of the window), `items` (same shape as `DropdownMenu`), `onSelect(item)`, `onClose()` and `open`. Open it from `onContextMenu` (and from `Shift+F10` / the menu key on the focused row).

- Same surface and rows as `DropdownMenu`: `bg-popup`, `border-menu`, `radius-lg`, 24px rows, `selection` for the active row. `MenuList` is the shared list if you need the menu inside your own popup.
- It only repeats actions that exist elsewhere (inspector buttons, palette commands). Nothing lives only in a context menu.
- Order as Rider does: the default action first (what `Enter` does), then edit actions, then navigation, destructive last after a separator.
- Show every shortcut. The context menu is where keys are learned.
- Select the row before opening, so the menu and the inspector talk about the same record.
- Clamp `x` / `y` so the menu stays 8px inside the viewport; the component does not measure itself.
- Keys: opens with the first item active; `Up` / `Down`, `Home` / `End`, type-ahead, `Enter`, `Esc`. Closing returns focus to the row.
- The settings menu at the foot of the `ToolStripe` is this component with `x={45}` and `bottom={29}`: it opens with the current theme active (`defaultActiveId`), a pick closes it, and closing returns focus to the gear. `ignore` names the trigger (a selector), so a second press on the gear closes the menu instead of closing and reopening it.
- Phone: a long press opens a `BottomSheet` with the same items instead.

Markup: `div[style="position:fixed"] > div.ah-menu[role=menu] > div.ah-menu__item...` (see `DropdownMenu`).

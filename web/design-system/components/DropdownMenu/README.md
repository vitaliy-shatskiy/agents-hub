# DropdownMenu

A button that opens a menu under itself: sort and filter choices, the "More actions" overflow.

**You provide:** `label`, `items` (`{ id, label, icon?, kbd?, checked?, radio?, disabled?, danger? }`, `{ separator: true }` or `{ group: 'Title' }`), `onSelect(item)`, and optionally `variant`, `size`, `icon`, `iconOnly`, `align="end"`, `open` / `onOpenChange`, `locked` / `onLockedClick`.

- The trigger is a `Button` with a 16px `chevron-down` at the end (not for `iconOnly`), `aria-haspopup="menu"` and `aria-expanded`.
- The menu is measured from Rider's popups: `bg-popup` (the window color, not the island color), 1px `border-menu`, `radius-lg`, `shadow-toast`, padding 6px top and bottom and 7px at the sides, min width 200px, `space-4` below the trigger.
- Items are 24px rows with `radius-sm` and 2px between them; the active row is `selection`, exactly as a selected tree row. Separators are 1px `border-menu` with 3px above and below.
- If any item has an icon or a check, every row reserves the 16px icon column so labels line up. A checked item shows `checkmark`; state is never a colored label. Items that exclude each other (the three themes) set `radio: true` on each: the look is the same, the role becomes `menuitemradio`.
- Shortcuts sit right-aligned in `text-secondary`, written as text ("Ctrl+D"), as Rider does in menus.
- `danger` colors only the icon in `error`; the label stays `text` and the action still confirms in a `Dialog`.
- Keys: `Down` on the trigger opens; in the menu `Up` / `Down` move (wrapping), `Home` / `End` jump, a letter jumps to the next item starting with it, `Enter` or `Space` runs, `Esc` closes and returns focus to the trigger, `Tab` closes.
- An item with both `icon` and `checked` keeps its icon and shows the check mark at the end of the row: the status and priority menus.
- `locked` (the reason) with `onLockedClick`: a menu of writes in a session that may not write (bulk Status, bulk Priority in a read-only session). The trigger keeps its place, its label and its `chevron-down` (in `icon-disabled`), looks like `Button locked`, and the menu never opens; a click or `Down` calls `onLockedClick`.
- A menu whose checked items narrow what a pane shows (the Activity filter): give the dropdown `className="ah-dropdown--on"` while anything is off; the trigger keeps the pressed look (`bg-chip`) and its label says what is listed. A pick toggles one item and closes the menu.
- A menu whose items are checkboxes may disable the ones that cannot change and say why at the end of the row (`kbd: 'always'`): the columns menu.
- At most 12 items; group with separators or `group` titles. Deeper choices go to a `Dialog` or the command palette: no submenus.
- Phone: rows become `size-touch` (48px) with 16px text; for more than five items use a `BottomSheet`.

Markup: `div.ah-dropdown(.ah-dropdown--end) > button.ah-btn[aria-haspopup][aria-expanded] + div.ah-menu[role=menu] > div.ah-menu__item(.ah-menu__item--active|--danger)[role=menuitem|menuitemcheckbox] > span.ah-menu__icon + span.ah-menu__label + span.ah-menu__kbd`; `div.ah-menu__sep`; `div.ah-menu__group`.

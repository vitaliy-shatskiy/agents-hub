# BottomSheet

Phone only: a panel that slides up from the bottom edge to show details or actions for one record, replacing the desktop inspector, menus and dialogs.

**You provide:** `title`, the body as children, optional `actions` (one or two `touch` buttons), `open` and `onClose`.

- Use below `bp-phone` wherever the desktop shows an `Inspector`, a `ContextMenu`, a `DropdownMenu` or a `Dialog`.
- `bg-island` with `radius-xl` top corners, 1px `border-popup` top edge, `shadow-popup`, over `bg-scrim`. Max height 85% of the screen; the body scrolls, the header and actions do not.
- Header: 48px, a grabber above it, the `title` style heading and a 44px close button (2 + 44 + 2). The title is words ("Review task"); the record's id goes in the body in mono.
- Body rows are `.ah-row.ah-row--touch`: 48px tall = 13 + 22 + 13, 16px text, a native 20px icon (14 + 20 + 14), and a value or chevron on the right.
- The sheet of a record follows one order: `.ah-sheet__chips` (what it is, its state), a `Banner` in `.ah-sheet__note` when something needs attention (a check, a mismatch), `dl.ah-sheet__fields` (label in 12px `text-secondary` over the value in `touch`, `dd.ah-mono` for a path with its line), then groups: an `h3.ah-sheet__group` with a count `Badge` over either a `Tree touch flush` of rows that lead somewhere (connections, references) or plain `.ah-sheet__line` rows (columns of a table: name, type, a key tag). A row that leads to another record replaces the sheet's content; it does not stack a second sheet.
- The title of a sheet is the record's name; a path or an id is set in mono, a thing no longer in force is struck through.
- Actions are equal-width 48px `touch` buttons, primary on the right. At most two.
- Closes on the close button, a tap on the scrim, or `Esc` with a hardware keyboard. The component does not move focus: put focus on the sheet's first control when it opens and back on the row that opened it in `onClose`.
- Bottom padding includes the safe-area inset.
- This component has no Rider source: it is an addition for the phone, drawn with the same tokens.

Markup: `div.ah-layer.ah-sheet-layer(.ah-layer--inline) > div.ah-scrim + div.ah-sheet[role=dialog] > .ah-sheet__grabber + .ah-sheet__header > h2.ah-sheet__title + button` `+ .ah-sheet__body + .ah-sheet__actions`; in the body `.ah-sheet__chips`, `.ah-sheet__note`, `dl.ah-sheet__fields > div > dt + dd`, `h3.ah-sheet__group`, `.ah-sheet__line`.

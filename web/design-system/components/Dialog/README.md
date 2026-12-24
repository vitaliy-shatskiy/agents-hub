# Dialog

A modal window for a decision or a short form: confirm a destructive action, create a task, edit settings of one thing.

**You provide:** `title`, the body as children, `actions` (buttons, primary first), optional `footerStart` (a checkbox or help link on the left), `onClose`, `open`, `wide` or `width`.

- Measured from Rider's dialogs: `bg-island` surface with 1px `border-popup`, `radius-lg`, `shadow-popup`, centered over `bg-scrim`. 480px wide (`size-dialog`), `wide` is 640px.
- Box math: header 40px = 12 + 16 + 12 with the title in `heading` and a ghost close button; body padding `space-16`; footer 50px = 11 + 28px button + 11. Header and footer are separated by `border-divider` lines.
- Footer buttons are right-aligned, `space-12` apart, at least 72px wide. The primary button is the leftmost of the group, as in Rider on Windows ("OK", "Cancel", "Apply"). One primary.
- The title is the action as a question or a noun phrase: "Drop task ah-7c0a?", "New task". The primary button repeats the verb: "Drop task", never "OK" for a destructive action.
- A destructive confirm says what is lost in one sentence and uses the `danger` button as its action; focus starts on Cancel (`data-autofocus`).
- Forms: labels above fields, one column, `space-12` between fields. More than six fields means it is a page, not a dialog.
- Focus moves into the dialog on open (the first field, or the element with `data-autofocus`), `Tab` cycles inside, `Esc` and the scrim call `onClose`, and focus returns to the opener on close.
- A step that needs a fresh passkey (switching a memory directory, removing a passkey) says so on the action: "Switch with passkey", "Remove with passkey" (a `danger` button), `permission` glyph. While Windows Hello asks, the dialog stays open with everything in it visible, the primary is disabled and one `InlineStatus` in `footerStart` says where it stands: "Confirm in Windows Hello..." (busy), "Cancelled. Nothing changed." (neutral, the dialog stays), "Passkey not accepted. Try again." (error). Success closes the dialog and the work starts where it shows.
- Adding a passkey is two steps in one dialog: "Confirm with a passkey you already have", then "Create the new passkey", as a numbered list in the body (the current step bold, a done step with a `checkmark`). Each step has its primary ("Confirm with passkey", then "Create passkey") and the moments of a passkey step; a cancel leaves the dialog on its step and changes nothing.
- Never stack dialogs. A dialog may open a `DropdownMenu`, not another dialog.
- Phone: use a `BottomSheet`; a dialog below `bp-phone` only for a two-button confirm.

Markup: `div.ah-layer.ah-dialog-layer(.ah-layer--inline) > div.ah-scrim + div.ah-dialog(.ah-dialog--wide)[role=dialog][aria-modal][aria-labelledby] > .ah-dialog__header > h2.ah-dialog__title + button` `+ .ah-dialog__body + .ah-dialog__footer > .ah-dialog__footer-start + buttons`.

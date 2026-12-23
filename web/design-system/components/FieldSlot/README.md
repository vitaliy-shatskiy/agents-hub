# FieldSlot

One field of a record with its own editor: a titled slot that reads by default and edits in place. The description, design, acceptance, notes and dates of a task card are five of them.

**You provide:** `title`, the read view as children, `onEdit()` and `editing`, the editor (`editor`, or a child marked `data-slot="editor"`), `onSave()`, `onCancel()`. Optional: `count`, `note` (a remark after the title: "append-only"), `changed`, `readOnly`, `editKbd`, a child marked `data-slot="notice"` and one marked `data-slot="actions"`, `footNote`, `locked` (the reason) with `onLockedClick`.

- Head: the title in `heading`, then a `border-subtle` rule to the edge and, at the end, a small ghost Edit button. 24px tall. Slots stack `space-20` apart.
- Reading is the default state. Edit swaps the body for the editor in place, with Save (primary, `Ctrl Enter`) and Cancel (`Esc`) under it. Only one slot edits at a time; the others stay readable.
- `readOnly` removes the Edit button: the as-of view of a card, an append-only thread, a derived value.
- `changed` adds a "changed since" chip to the head. It is only for the as-of view: the field differs today from what is shown.
- A conflict goes into the `notice` slot as a `Banner`, above the editor: "Changed by agent in s:9c1e04b7 while you were editing" with Review, Keep mine and Take theirs. Review opens a `Dialog` with one `ConflictField` per changed field. Never overwrite silently, never drop what was typed.
- `footNote` is one line next to Save and Cancel while editing, an `InlineStatus` that says what Save does now. Signed out: "Signed out: Save keeps it here and sends it after sign-in." Such a Save closes the editor, keeps the new text in the slot and puts a warning chip "waits for sign-in" in `note`; after sign-in it is sent and the chip goes. An edit still open at sign-in stays open with its text: nothing half-typed is saved for the owner, and the sign-in toast says it is still open.
- An empty field says so in one `text-secondary` line ("No design notes") and keeps its Edit button.

- `locked`: the Edit button stays, locked (see `Button locked`), in a read-only session; `readOnly` removes it (an as-of view, where nothing is editable by anyone). A locked field never opens its editor.

Markup: `section.ah-slot(.ah-slot--editing) > div.ah-slot__head > h4.ah-slot__title, span.ah-badge, span.ah-slot__note, span.ah-chip, span.ah-slot__rule, button.ah-btn`; then the body, or the notice, the editor and `div.ah-slot__foot` (Save, Cancel, `span.ah-slot__footnote`).

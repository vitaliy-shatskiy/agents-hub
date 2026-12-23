# ShortcutHints

A row of key caps with what they do, for the bottom of a popup, a dialog, an empty state or a list.

**You provide:** `items`: `[{ keys, label, onClick? }]`. Keys separated by spaces become separate caps (`"Ctrl K"`).

- Each hint is the cap or caps, then a verb in lowercase: `Enter` run, `Esc` close. Text is `small` in `text-secondary`; caps are 16px `Kbd`.
- `space-4` between cap and word, `space-12` between hints; the row wraps.
- A hint is also a button: give every hint an `onClick` that does what the keys do, so the mouse reaches the same action. It gets a `bg-hover` fill on hover and a focus ring. A hint without `onClick` is plain text; use that only for keys that have no single action (arrows).
- Three to five hints, most used first. Only keys that work in the current context.
- Write keys as on the Windows keyboard: `Ctrl`, `Shift`, `Alt`, `Enter`, `Esc`, `Del`, arrows as glyphs. One key per cap.
- Placement: palette footer (built in), dialog `footerStart`, `EmptyState` `hints`, the footer of a `ToolWindow`.
- Hidden below `bp-phone`.
- The cap style is an addition: Rider prints shortcuts as plain grey text, which this system keeps inside menus.

Markup: `div.ah-hints > span.ah-hints__item | button.ah-hints__item.ah-hints__item--btn > kbd.ah-kbd | span.ah-keys + text`.

# ConflictField

One field that the owner was editing while an agent changed it: mine next to theirs, and the choice. Stack one per field in a `Dialog` opened by "Review" on the concurrent-change notice.

**You provide:** `field`, `mine` and `theirs` (two strings for a text field, or two nodes for a value), `mineBy` and `theirsBy` (the props of `Provenance`), `choice` / `onChoice('mine' | 'theirs' | 'merge')` (or `defaultChoice`), and for text `merged` / `onMerged(text)`. `note` is a short remark after the name ("Markdown"). `only` (`'mine'` or `'theirs'`) with `onlyWhy` when one side cannot be chosen.

- Head: the field name, a rule, a `SegmentedControl`: Keep mine, Take theirs and, for text, Merge text.
- Two equal columns, Mine on the left. Each: its name, who and when, then the value. Text is a wrapping `CodeBlock` with line numbers; the lines the two texts do not share are marked `~` on `diff-changed-bg` on both sides.
- The kept side has a 1px `accent` edge and a "kept" chip; the other one has neither and keeps its full contrast. Under Merge neither is marked.
- Merge text adds a mono `Textarea` under the two columns. It starts from `merged` (or from mine) and is what gets saved.
- A value that is not text (a date, a priority) has no Merge: one of the two wins.
- `only="theirs"`: the other choice stays visible but disabled, with `onlyWhy` as its tooltip, and Merge is not offered. Used while a memory directory is still file-owned: the file wins ("Import the file again") until the directory is switched. Say the reason in a line above the field as well; a disabled control does not explain itself.
- The two sides can be renamed with `labels` (`{ mine, theirs, keepMine, takeTheirs, merge, kept }`) when they are not the owner and an agent: "Generated from facts" against "File on disk", with "Keep the facts" and "Take the file edit". `maxHeight={false}` shows both texts in full.
- Nothing is saved by choosing. The dialog's Apply (`Ctrl Enter`) saves all fields at once; its footer repeats the choices in words. `Esc` goes back to the edit with nothing lost.

**Do not** resolve silently, pre-select "theirs", or show a single merged diff without the two originals.

Markup: `section.ah-conflict > div.ah-slot__head > h4.ah-slot__title, span.ah-slot__rule, div.ah-seg`; `div.ah-conflict__sides > div.ah-conflict__side(.ah-conflict__side--chosen, --dropped) > div.ah-conflict__who, div.ah-code | div.ah-conflict__value`; `div.ah-field > textarea.ah-textarea`.

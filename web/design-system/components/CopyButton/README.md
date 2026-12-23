# CopyButton

Copies a value: the icon turns into a check and the label into "Copied" for 1.5s, and screen readers hear it once.

**You provide:** `text` (or a function that returns it), `label` (default "Copy"; "Copy path", "Copy URL"), `iconOnly`, `done` (docs and still frames), `onCopy`.

- A ghost small `Button` with `copy`; copied: `checkmark` in `success-text` and "Copied" for 1500ms, then back. A polite status says "Copied to the clipboard".
- "Copied" shows only when the browser confirms the copy. A blocked clipboard shows `warning-empty` in `warning` and "Not copied" for 1500ms (tooltip: select the text and press Ctrl+C; status "Not copied: the browser blocked the clipboard"). `onCopy` runs only after a copy that worked.

Markup: `span.ah-copy(.ah-copy--done|.ah-copy--failed) > button.ah-btn + span.ah-sr[role=status]`.

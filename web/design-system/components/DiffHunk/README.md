# DiffHunk

One hunk of a diff that folds: where it is in the file, what it adds and removes, the terms it shares with what cites the file, and its lines.

**You provide:** `range` ("lines 10-13"), `added`, `removed`, `terms` (the terms of the fact this hunk names), `open` / `onToggle`, `code` and `marks` (diff marks by line, 1-based: `{ 3: 'removed', 4: 'added' }`); optional `none` (said instead of the tags when there are none; default "no term of the fact"), `lang`, `wrap` (default true).

- The head is one button, 28px: the chevron, the range in mono, `+N` in `success-text` and `-N` in `error-text` (each also says added or removed to screen readers), then the terms as 18px tags in mono on a `border` outline, or "no term of the fact" in `text-secondary`. `aria-expanded` carries the state; `Enter` and `Space` fold it.
- Open, the lines follow as a `CodeBlock` without line numbers or a header, with the diff marks: the hunk is read as a change, not as a file.
- Order and state belong to the caller: the hunks that name a term first and open, the others folded; the fact card lists at most 300 lines and says where the rest is.
- `bg-raised` with a `border-subtle` outline and `radius-sm`, so a list of hunks reads as one stack without extra rules.

Markup: `section.ah-hunk(.ah-hunk--open)(.ah-hunk--match) > button.ah-hunk__head[aria-expanded] > svg + span.ah-hunk__range + span.ah-hunk__count > span.ah-hunk__add + span.ah-hunk__del` `+ span.ah-hunk__terms > span.ah-hunk__term` (or `span.ah-hunk__none`) `+ div.ah-code.ah-hunk__code`.

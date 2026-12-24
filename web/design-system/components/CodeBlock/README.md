# CodeBlock

Read-only code, JSON or a log with Rider's syntax colors, line numbers, an optional highlighted line and diff marks.

**You provide:** `code`, `lang` (`json`, `csharp`, `ts`, `js`, `sql`, or `text` / `log` for no coloring), optional `title` (a file name), `startLine`, `highlight` (line numbers), `diff` (`{ [line]: 'added' | 'removed' | 'changed' }`), `lineNumbers`, `maxHeight`, `copy`.

- Text is `code` (13px mono on a 22px line, Rider's editor metrics) on `bg-island` with a 1px `border-subtle` and `radius-sm`. The header is 28px on `syntax-fold` with the file name in mono, the language, and a copy button.
- Colors are the `syntax-*` tokens: `keyword` blue, `type` purple, `string` sand, `number` pink, `comment` green, `function` teal, `property` cyan, plain `text`. JSON maps keys to `property`, strings to `string`, numbers to `number`, `true` / `false` / `null` to `keyword`.
- Measured from the Rider editor screenshots: text, keyword, type, string, function, property, line number, current line, selection highlight. Not in the screenshots: `syntax-comment` and `syntax-number` are Rider's Islands Dark default scheme values; no light value is measured from a screenshot.
- Line numbers are `syntax-line-number`, right-aligned, separated by a `border` rule. `highlight` paints `syntax-line-current`.
- Diff lines carry a `+`, `-` or `~` mark in the gutter in addition to the `diff-*-bg` tint: the sign is the signal, the color repeats it.
- Long lines scroll horizontally. `wrap` breaks them instead: for prose shown as source (a description in a conflict review), never for code. Cap the height with `maxHeight` in an inspector.
- `onLineClick(line)` makes lines pickable: the pointer over a line shows `bg-hover`, a click reports its number, and `Up` / `Down` in the focused block move the pick. Pair it with `highlight` to show what the picked line belongs to (the lines of one fact in a generated file).
- The tokenizer is a small built-in one for display, not a parser. For another language pass `lang="text"` or extend `CodeBlock.tokenize`.
- The scroll area is focusable so it can be scrolled from the keyboard. The copy button announces "Copied".
- Inline code inside a sentence is just `.ah-mono`; no background.

- The text is left-aligned whatever its container says, inside an `EmptyState` too.

Markup: `div.ah-code(.ah-code--plain, .ah-code--wrap) > div.ah-code__header > span.ah-code__title + span + button.ah-code__copy` `+ div.ah-code__scroll > pre.ah-code__lines > div.ah-code__line(--hl|--added|--removed|--changed) > span.ah-code__ln + span.ah-code__mark + span.ah-code__text > span.ah-tok-{type}`.

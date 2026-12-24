# Prose

Long-form text: a description, a design note, the text of a note or a fact. The one text style above the 12px UI base.

**You provide:** `text` (Markdown), or children that are already markup.

- 13px on a 20px line, `text`, wrapping anywhere. Paragraphs are `space-8` apart; the last block has no bottom margin.
- With `text` the reference component renders a small Markdown subset: paragraphs, `-` and `1.` lists, `##` headings, `>` quotes, inline code and bold. The product uses a full Markdown renderer and gives its output the same class.
- Headings inside prose are 13px semibold: structure, not size. Inline code is 12px mono on `bg-hover`. Links are `text-link`, underlined on hover. A quote has a 2px `border` edge and `text-secondary`.
- The block form is never used in rows, controls or chrome, and never for a single line: that is `body`, or `inline` when the line carries marks.
- A code block inside long-form text is a `CodeBlock`, not prose.
- `[[name]]` is a link to a memory card: mono, `text-link`, brackets kept, because that is how it reads in the file.
- `inline` renders the same marks (`code`, bold, `[[links]]`) inside a line of UI text with no blocks: a table cell, a row title.

Markup: `div.ah-prose > p | ul | ol | h4 | blockquote`, inline `code`, `strong`, `a`.

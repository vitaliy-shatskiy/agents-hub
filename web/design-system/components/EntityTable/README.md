# EntityTable

A database table or record type as a diagram node: the name, then one row per column with key icons and types.

**You provide:** `name`, `columns` (`{ name, type, key?: 'pk' | 'fk', diff? }`), optional `count` (rows), `icon`, `state` (`planned`), `tag`, `end`, `tooltip`, `selected`, `dimmed`, `x` / `y` / `width`, `onClick`, `maxRows`, `flags`, `tabIndex`, `onKeyDown` and, inside a `Diagram`, an `id`. A column may carry a `title`, `keep` and `self`.

- Header is 28px: a 16px `table` icon, the name in `heading`, an optional row-count badge, with a `diagram-stroke` line under it. Column rows are 24px in mono: a 12px key slot, the column name, the type right-aligned in `text-secondary`. Min width 208px.
- Keys are icons with names, not colors: primary key `permission` (a key glyph) in `icon` with the column name in medium weight, foreign key `link` in `icon-muted`. Each has an accessible name ("Primary key").
- Order columns as in the schema: primary key first, then foreign keys, then the rest.
- Same states as every diagram node: dashed border = planned, 2px blue outline = selected, dimmed when off the selected path. `tag` is one word in the header for what the line style already says (`tag="planned"`); `end` is a node after the name: the `time` icon of a check, a `+` for a table added since.
- With `onClick` the table is one tab stop and `Enter` or `Space` acts on it. The first click selects, a click on the selected table acts, as on a node.
- Inside a `Diagram` pass a table as a node with `entity` (see `Diagram`): it then takes the diagram's selection (`aria-current`), dimming, focus ring (2px `focus-ring`, 2px off) and arrow keys. `id` becomes `data-entity` and `data-node`, so an edge with `points` can end on a row. The height of a table follows from its rows (24px each under the header), which is what a router needs to know.
- A module of tables is laid out in columns of equal height, tables in schema order; references run in the gutters between the columns, one lane per target table, and enter the row of the foreign key. A reference without a constraint (an id kept as text) has no arrowhead and is named "soft reference" in the legend. Tables of other modules that are referenced stand outside the module as plain nodes.
- Schema changes: `diff` on a column tints the row with `diff-*-bg` and puts `+`, `-` or `~` in the key slot; a removed column is struck through.
- Types are written as the database writes them, lowercase: `uuid`, `text`, `timestamptz`.
- `maxRows`: a longer table shows `maxRows - 1` columns and a last row "+N more columns" (`more-options`, the text in `text-secondary`, the hidden columns in its tooltip). Key columns and columns marked `keep` (a soft reference a line starts from) are always among the shown ones, in schema order; the hidden ones are the last plain columns. `EntityTable.visibleColumns(columns, maxRows)` returns `{ shown, hidden }`, so a router finds the row of a column. The Atlas uses 10.
- `self` on a column is a reference to a row of the same table: the word "self" after its type, as a tag, and no line.
- `flags` are said after the name to screen readers ("parent_id references the table itself", "3 more columns not shown").
- Connect tables with `Diagram` edges from foreign key to primary key, labeled with the relation ("1..n") only when it is not obvious.
- The row layout follows DataGrip's structure view; the node frame is an addition.

Markup: `div.ah-entity(.ah-entity--abs|--planned|--selected|--dimmed)[role=table][data-entity] > div.ah-entity__head > svg + span.ah-entity__name + span.ah-tag + span.ah-badge` `+ div.ah-entity__row(.ah-entity__row--added|--removed|--changed) > span.ah-entity__key(.ah-entity__key--pk) + span.ah-entity__col + span.ah-entity__type > span.ah-entity__self`; the cut is `div.ah-entity__row.ah-entity__more`.

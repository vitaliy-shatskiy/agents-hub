# MatrixCell

One cell of a matrix or heat map: a value on one of five heat steps; `Matrix` lays cells out with row and column headers.

**You provide:** to `MatrixCell`: `value`, `heat` (1 to 5), `empty`, `icon`, `tone` (`warning`, `error`), `state` (`planned`), `diff`, `selected`, `dimmed`, `label`, `onClick`. To `Matrix`: `rows` and `cols` (strings, or `{ label, title?, note?, end?, tone?, planned? }`), `cell(row, col, i, j)` returning cell props (plus `inert` for a cell that takes no click), `selected` (`{ row, col }`, `{ row }` or `{ col }`), `onCellClick(i, j)`, `onRowClick(i)`, `onColClick(j)`, `sticky`, `colHeaders="vertical"`, `corner`, `touch` and a `label`.

- Cells are 28px squares at least (`size-row-table`), 2px apart, `radius-xs`, value in mono `data-small`, centered.
- The heat scale is one hue from dark to light on the dark theme and light to dark on the light theme: `heat-1` to `heat-5`. Steps 1 and 2 are close to the surface on purpose, so "almost nothing" recedes; neighbouring steps are at least 10 L* apart in both themes. Each step has its own text color, `heat-ink-1` to `heat-ink-5`, chosen for 4.5:1.
- The number is always printed in the cell. The color shows the pattern, the number carries the value. Never a bare colored square.
- Bin values into the five steps with fixed thresholds and state them in the `Legend` (`kind: 'heat'`).
- `empty` is a hollow cell with a `border-subtle` outline and a middle dot: "no data" must look different from "zero".
- Selected is a 2px `diagram-stroke-selected` ring. With a selected cell, cells outside its row and column are dimmed; a selected header (`{ row }` or `{ col }`) keeps its own line. A header is a button only when `onRowClick` / `onColClick` is given; the selected one is semibold with `aria-pressed`.
- `tone` marks a cell that needs attention and always comes with an icon: `error` (`error-bg`, an `update` icon) for a reference on a cycle, `warning` (`warning-bg`, a `warning` icon) for a version conflict. A header takes the same `tone` as text color. Say what the tone means in the `Legend`.
- `state="planned"` is a dashed outline without fill, the same line style as a planned node. `diff` outlines the cell in the diff color (`added`, `removed`, `changed`).
- A cell on the diagonal of a square matrix is `dimmed` and `inert`: it is the project itself.
- For yes/no matrices (agent x capability, project x project) use `icon` instead of heat: `checkmark` for the plain case and a second icon for the second kind (`unrelated` for a transitive or test-only reference). An icon cell has no number, so its `label` and `title` carry the sentence ("AgentsHub.Mcp uses System.Text.Json 8.0.5").
- Column headers are centered above, row headers right-aligned, both `small` in `text-secondary`. Up to about ten columns: shorten the names and keep them horizontal. A wide matrix (25 projects, 60 packages) sets `colHeaders="vertical"`: the names read bottom to top in 28px columns, and a header object's `note` (a version) follows the name in mono. A name is cut at the front ("...ons.DependencyInjection"), because the end tells two packages apart; the full name is the `title`.
- `sticky` keeps the header row at the top and the header column at the left of the nearest scrolling box, on `diagram-canvas`. `corner` is the text of the top left cell and says how to read the matrix ("references / is referenced by").
- A matrix has no cap: every reference is a cell. Narrow it instead: a chip that leaves only the rows and columns of the cycles, or of the version conflicts.
- Phone: `touch` makes the rows 44px tall so a row header is a tap target that opens a `BottomSheet` for that row; cells keep their size and take no taps (give no `onCellClick`), column headers are not buttons.
- Steps 2 to 4 are Rider blues (selection, primary button, link); steps 1 and 5 extend the ramp and are not in the screenshots.

Markup: `div.ah-matrix(.ah-matrix--sticky)(.ah-matrix--vcols)(.ah-matrix--touch)[role=table] > span.ah-matrix__corner + span|button.ah-matrix__col[role=columnheader] ... span|button.ah-matrix__row[role=rowheader] + span|button.ah-cell(.ah-cell--heat-{n}|--empty|--warning|--error|--planned|--added|--removed|--changed|--selected|--dimmed)[role=cell]`; a header holds `span.ah-matrix__text`, `span.ah-matrix__note`, `span.ah-matrix__end` and takes `.ah-matrix__head--btn|--selected|--warning|--error|--planned`.

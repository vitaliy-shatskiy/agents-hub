# LinkList

The links of a record, grouped by link type. Each row is the other task: direction, project and id, title, status.

**You provide:** `groups` (`{ type, readiness?, count?, links: [{ direction, code, project, title, status?, until?, work? }] }`) and `onOpen(link)`.

- Order of groups: the four types that affect readiness first (`blocks`, `parent-child`, `waits-for`, `conditional-blocks`), each marked with a "readiness" chip and a lock; then the others by name. A custom type is a group like any other.
- Group head: the type in mono, the chip, the count, a rule to the edge.
- Row, 28px: a 12px arrow for the direction (right is outgoing, left is incoming; the tooltip says it in words), the project badge with the id, the title cut with an ellipsis, the status chip in its compact wording.
- A row is a link, not a selection: one click opens the other task in the preview tab. Hover is `bg-hover`.
- Adding a link (`L`) is a button in the slot head above the list. It opens a `Dialog`: the type (a menu, the four readiness types first), the direction as a `SegmentedControl` ("DM-142 blocks it" / "it blocks DM-142"), a search field with the matching tasks in a `DataTable`, then the link as a sentence. A readiness link that will make a task blocked says so in the footer before it is added. `Ctrl Enter` adds.
- A row that is not a task takes `icon` instead of a project: the icon and `code` in mono (a memory card file, a fact id). `end` replaces the status chip with your own node (a line number, a validity range and a state chip). Leave `direction` out and the arrow is not drawn. `current` marks the row of the record being viewed (`selection-inactive`). `heads={false}` drops the group heads when the slot title already names the list: "Appears in", "Supersede chain".
- A long name in an `icon` row (a file) is cut with an ellipsis and never takes more than 72% of the row; the full name is the tooltip.
- On a graph the groups are edge types, the row is the node at the other end (its type icon, its name, its type as the title) and `end` is where the edge came from ("file", "commit", "by hand" with the icon).
- A group that lists only a part of its links says so in its head: `count: '6 of 15'` replaces the number of rows (search results grouped by view).
- No links: one `text-secondary` line.

Markup: `div.ah-links > section.ah-links__group > h4.ah-rule-title > span.ah-mono, span.ah-chip, span.ah-badge`; `button.ah-links__row > svg, span.ah-project, span.ah-links__title, span.ah-chip`.

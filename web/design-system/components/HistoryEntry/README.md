# HistoryEntry

One version in the history of a record: when, who, and what changed field by field. The History tab of a task card is a list of them, newest first.

**You provide:** `at` (`DD.MM.YYYY HH:mm:ss`), the provenance (`who`, `icon`, `session`, `account`, `model`, `tokens`), `changes` (`{ field, from?, to?, note?, diff? }`), `current` for the newest version, `selected` when the card shows this version, `onViewAsOf()`.

- Head: the timestamp in mono with seconds, then the provenance, then "View as of this" at the end. The newest version says "current" and has no button.
- A change is one line: the field name in `text-secondary`, the old value, an arrow, the new value, both in mono: `status` `open` -> `waiting`. A change with only `to` is an addition (`labels` `+needs-owner`), with only `note` a remark ("note added").
- A text field does not print its values: pass `diff` and the line gets a "show diff" link that opens a `CodeBlock` with added and removed lines. Collapsed by default.
- "View as of this" turns the whole card read-only at that version; the entry is then drawn in `selection-inactive` and its button says "Viewing this version".
- The list is paged: show the count ("5 of 5 versions") and load older ones on demand. Filters above the list: field, and who made the change (owner or agents).

Markup: `li.ah-hist(.ah-hist--selected) > div.ah-hist__head > time.ah-hist__at, span.ah-chip, span.ah-prov, button.ah-hist__view`; `ul.ah-hist__changes > li.ah-hist__change > span.ah-hist__field, span.ah-hist__from, svg, span.ah-hist__to, span.ah-hist__note, button.ah-link, div.ah-code.ah-hist__diff`.

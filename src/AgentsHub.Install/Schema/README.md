# Schema

The upgrade's schema check of the preflight copy and the task count guard. The upgrade verb calls `SchemaReader.Read` on the backup copy (before), on the preflight's migrated copy (expected) and on a verified copy of the live database after the swap (after), then `SchemaCheck.Check`; it calls `TaskCount.Compare` on the verified copies before and after the swap.

| File | What it does |
|---|---|
| `SchemaReader` | the snapshot of a copy: objects from `sqlite_master`, table shapes from `pragma_table_xinfo`, `pragma_foreign_key_list`, `pragma_index_list`, row counts |
| `SqlText`, `TableDefinition` | the CREATE TABLE text parser: parts (code, string, name, comment), masking, top level, one-line form, constraints, options, column extras |
| `SchemaComparison` | difference lines between two snapshots and between two shapes of a table |
| `RowGuard` | fewer rows in a table of the backup; derived tables left out |
| `SchemaCheck` | the verdict: `SchemaCheckPassed` (a line) or `SchemaCheckRefused` (the reason) |
| `TaskCount` | the task count of two verified copies may not fall |

## Invariants

- Only copies are read, opened read-only and unpooled: never the live database, never a write, no handle left behind (the caller deletes the copies).
- Order: what the migration did (before -> expected) is judged first and may only add; then after must equal expected exactly, tables also by CREATE text. Allowing the schema change accepts both and says so in the line.
- No expected schema is a refusal, never a pass.
- A table is compared by its shape (columns with every compared field, foreign keys, constraints, constraint indexes, options), so an EF rebuild that changes nothing passes; virtual tables and every other object by their SQL text.
- Additions that change an existing table's behaviour are alterations: a new trigger, a new UNIQUE index on a table the backup has, a new column that is NOT NULL without a default, in the primary key, or generated.
- The row guard skips `sqlite_*` and the FTS5 shadow tables `_data`, `_idx`, `_docsize`, `_config` of the backup's FTS5 tables, never `_content`.
- Difference lines are part of the output: the tests read them word for word.

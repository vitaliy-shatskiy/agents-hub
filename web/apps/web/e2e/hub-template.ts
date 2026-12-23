// The template slot: global setup seeds one hub once; each worker copies its data and rewrites the absolute paths stored
// in the database.
import { cpSync, existsSync } from "node:fs";
import { basename, dirname, join, resolve } from "node:path";
import { DatabaseSync } from "node:sqlite";
import { slotRoot } from "./hub";

/** Never a Playwright parallelIndex, so readState accepts its state file while it seeds. */
export const templateSlot = 999;
export const templateRoot = () => slotRoot(templateSlot);

/** Files of the template's root that belong to its own run, never to a copy: its state, its log, its marker and its link pool (a link
 * is single-use). */
const ownFiles = new Set(["state.json", "hub.log", "seeded", "links.json"]);

export function copyTemplate(root: string) {
  const from = templateRoot();
  if (!existsSync(join(from, "seeded"))) throw new Error(`the run's template hub ${from} was never seeded: global setup failed`);
  cpSync(from, root, { recursive: true, filter: (src) => !(resolve(dirname(src)) === resolve(from) && ownFiles.has(basename(src))) });
  rebasePaths(join(root, "data", "hub.db"), from, root);
}

/** The spellings a stored path may take: as built, with forward slashes, lower-cased. */
function spellings(path: string): string[] {
  const p = resolve(path);
  return [...new Set([p, p.replaceAll("\\", "/"), p.toLowerCase(), p.toLowerCase().replaceAll("\\", "/")])];
}

/**
 * Replaces every spelling of `from` with that of `to` in every text column, then reads the database again: a remaining
 * `from` throws, so no worker reads the template's directories.
 */
export function rebasePaths(dbFile: string, from: string, to: string) {
  const pairs = spellings(from).map((f, i) => [f, spellings(to)[i] ?? f] as const);
  const db = new DatabaseSync(dbFile);
  try {
    const all = db.prepare("SELECT name, sql FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'").all() as { name: string; sql: string | null }[];
    // a full-text table's shadow tables (<name>_data, _idx, ...) refuse writes; the virtual table itself takes the update
    const virtuals = all.filter((t) => /^CREATE VIRTUAL TABLE/i.test(t.sql ?? "")).map((t) => t.name);
    const tables = all.filter((t) => !virtuals.some((v) => t.name.startsWith(`${v}_`)));
    db.exec("BEGIN");
    for (const { name } of tables) rebaseTable(db, name, pairs);
    db.exec("COMMIT");
    const needle = resolve(from).toLowerCase().replaceAll("\\", "/");
    for (const { name } of tables) {
      const col = columnNaming(db, name, needle);
      if (col) throw new Error(`${dbFile}: ${name}.${col} still names the template root ${from}`);
    }
  } finally {
    db.close();
  }
}

function rebaseTable(db: DatabaseSync, table: string, pairs: readonly (readonly [string, string])[]) {
  const cols = db.prepare(`SELECT name FROM pragma_table_info(?)`).all(table) as { name: string }[];
  for (const { name: col } of cols) for (const [f, t] of pairs) db.prepare(`UPDATE "${table}" SET "${col}" = replace("${col}", ?, ?) WHERE typeof("${col}") = 'text' AND instr("${col}", ?) > 0`).run(f, t, f);
}

/** The first column of `table` whose value, text or blob (UTF-8 or UTF-16), names `needle` (lower case, forward slashes). */
function columnNaming(db: DatabaseSync, table: string, needle: string): string | undefined {
  const texts = (v: unknown) => (typeof v === "string" ? v : v instanceof Uint8Array ? Buffer.from(v).toString("utf8") + Buffer.from(v).toString("utf16le") : "");
  for (const row of db.prepare(`SELECT * FROM "${table}"`).all() as Record<string, unknown>[]) {
    const hit = Object.entries(row).find(([, v]) => texts(v).toLowerCase().replaceAll("\\", "/").includes(needle));
    if (hit) return hit[0];
  }
  return undefined;
}

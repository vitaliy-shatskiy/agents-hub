import { readdirSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { base, en } from "./en";
import { t } from "./t";

/** `en.tasks-core.ts` -> `{ area: "tasks-core", prefix: "tasksCore" }`: the area file's export and its keys' prefix. */
const areaFiles = readdirSync(import.meta.dirname)
  .map((f) => /^en\.([a-z-]+)\.ts$/.exec(f))
  .filter((m) => m !== null)
  .map(([file, area]) => ({
    file: file,
    area: area!,
    prefix: area!.replace(/-(\w)/g, (_, c: string) => c.toUpperCase()),
  }));

async function keysOf({ file, area, prefix }: { file: string; area: string; prefix: string }): Promise<string[]> {
  const module = (await import(`./en.${area}.ts`)) as Record<string, Record<string, string>>;
  const strings = module[prefix];
  if (!strings) throw new Error(`${file} must export const ${prefix}`);
  return Object.keys(strings);
}

describe("catalogue area files", () => {
  it("the base areas and the facts area exist (later areas add their own files beside them)", () => {
    expect(areaFiles.map((a) => a.area).sort()).toEqual(
      expect.arrayContaining(["facts", "settings", "shell", "tasks-activity", "tasks-board", "tasks-card", "tasks-core", "tasks-frame", "tasks-list", "tasks-waiting", "ui-frame", "ui-list", "ui-record"]),
    );
  });

  it("every key starts with its file's prefix", async () => {
    for (const a of areaFiles) {
      const stray = (await keysOf(a)).filter((k) => !k.startsWith(`${a.prefix}.`));
      expect(stray, `${a.file}: keys must start with "${a.prefix}."`).toEqual([]);
    }
  });

  it("no key is defined in two files, or in a file and the base catalogue", async () => {
    const seen = new Map<string, string>(Object.keys(base).map((k) => [k, "en.ts"]));
    const twice: string[] = [];
    for (const a of areaFiles) {
      for (const k of await keysOf(a)) {
        const first = seen.get(k);
        if (first) twice.push(`${k} in ${first} and ${a.file}`);
        else seen.set(k, a.file);
      }
    }
    expect(twice).toEqual([]);
  });

  it("the catalogue holds every key once: the base plus all area files", async () => {
    const total = Object.keys(base).length + (await Promise.all(areaFiles.map(keysOf))).flat().length;
    expect(Object.keys(en)).toHaveLength(total);
  });
});

/** Words after a `{count}` that are no plural noun. */
const notNouns = new Set(["is", "was", "has", "does", "as", "this", "its", "us", "matches", "ms"]);
/** Placeholders that hold a name, never a count. `row` and `col` are the names of a matrix cell's two projects ("{row} references
 * {col}": a name before a verb, never a count before a noun). */
const names = new Set(["type", "key", "id", "code", "name", "ref", "who", "row", "col"]);

/** The key's caller picks a sibling for 1: `<k>One`, or `...Many` / `.many` / `.other` / `-other` beside `...One` / `.one` / `-one`. */
function hasOne(keys: ReadonlySet<string>, k: string): boolean {
  if (keys.has(`${k}One`)) return true;
  for (const [many, one] of [
    [/Many$/, "One"],
    [/\.many$/, ".one"],
    [/\.other$/, ".one"],
    [/-other$/, "-one"],
  ] as const)
    if (many.test(k) && keys.has(k.replace(many, one))) return true;
  return false;
}

/** The counts of `text` printed before a plural noun (one adjective may sit between them) outside a plural block. */
function barePlurals(text: string): string[] {
  const outside = text.replace(/\{\w+, plural, one \{[^{}]*\} other \{[^{}]*\}\}/g, "");
  return [...outside.matchAll(/\{(\w+)\} (?:([a-z]+) )?([a-z]+s)\b/g)].filter((m) => !names.has(m[1]!) && !notNouns.has(m[3]!) && !(m[2] !== undefined && notNouns.has(m[2]))).map((m) => m[0]);
}

describe("plural forms ('1 edges', '1 nodes', '1 versions')", () => {
  it("a count before a plural noun goes through a plural rule, or the key has a One sibling the caller picks for 1", () => {
    const keys = new Set(Object.keys(en));
    const bare: string[] = [];
    for (const [k, text] of Object.entries(en)) if (barePlurals(text).length > 0 && !hasOne(keys, k)) bare.push(`${k}: "${text}"`);
    expect(bare).toEqual([]);
  });

  it("the One siblings it knows", () => {
    const keys = new Set(["a.countMany", "a.countOne", "b.many", "b.one", "c.other", "c.one", "d.n-other", "d.n-one", "e.other", "f.plain"]);
    expect(["a.countMany", "b.many", "c.other", "d.n-other", "e.other", "f.plain"].map((k) => hasOne(keys, k))).toEqual([true, true, true, true, false, false]);
  });

  it("an adjective between the count and the noun is still a count before a plural noun", () => {
    expect(barePlurals("{n} agent tokens")).toEqual(["{n} agent tokens"]);
    expect(barePlurals("{shown} of {total} source lines")).toEqual(["{total} source lines"]);
    expect(barePlurals("{n, plural, one {# agent token} other {# agent tokens}}")).toEqual([]);
    expect(barePlurals("{id} is retired")).toEqual([]);
  });

  it("t() picks the form by the count", () => {
    expect(t("graph.footer.edges", { count: 1 })).toBe("1 edge");
    expect(t("graph.footer.edges", { count: 2 })).toBe("2 edges");
    expect(t("graph.footer.edges", { count: 0 })).toBe("0 edges");
    expect(t("graphAsof.counts", { addedNodes: 0, addedEdges: 1, removedNodes: 1, removedEdges: 2 })).toBe("0 nodes and 1 edge added since, 1 node and 2 edges removed");
    expect(t("graphFrame.pile", { count: 1 })).toBe("1 node in a pile");
  });
});

import type { AtlasSet, AtlasViewId } from "./views";

/** A view's units (D180). */
export type AtlasUnitName = "nodes" | "edges" | "repositories" | "containers" | "components" | "scenarios" | "steps" | "tables" | "modules" | "references" | "projects" | "packages";
export interface AtlasUnit {
  unit: AtlasUnitName;
  count: number;
}

const ws = (c: string) => c === " " || c === "\t" || c === "\n" || c === "\r";

/** The end (exclusive) of the JSON value starting at `i` (whitespace skipped before it); -1 when the text is not well formed there. */
function valueEnd(s: string, i: number): number {
  const c = s[i];
  if (c === '"') {
    for (let j = i + 1; j < s.length; j++) {
      if (s[j] === "\\") j++;
      else if (s[j] === '"') return j + 1;
    }
    return -1;
  }
  if (c === "{" || c === "[") {
    let depth = 0;
    for (let j = i; j < s.length; j++) {
      const d = s[j];
      if (d === '"') {
        const e = valueEnd(s, j);
        if (e < 0) return -1;
        j = e - 1;
      } else if (d === "{" || d === "[") depth++;
      else if (d === "}" || d === "]") {
        depth--;
        if (depth === 0) return j + 1;
      }
    }
    return -1;
  }
  let j = i;
  while (j < s.length && !ws(s[j] as string) && s[j] !== "," && s[j] !== "}" && s[j] !== "]") j++;
  return j > i ? j : -1;
}

/** The raw JSON text of a top-level member, as C#'s `GetRawText` (the last wins on repeats); null if absent. */
export function rawMember(json: string, name: string): string | null {
  let i = 0;
  const skip = () => {
    while (i < json.length && ws(json[i] as string)) i++;
  };
  skip();
  if (json[i] !== "{") return null;
  i++;
  let found: string | null = null;
  for (;;) {
    skip();
    if (json[i] === "}") return found;
    if (json[i] !== '"') return null;
    const keyEnd = valueEnd(json, i);
    if (keyEnd < 0) return null;
    let key: unknown;
    try {
      key = JSON.parse(json.slice(i, keyEnd));
    } catch {
      return null;
    }
    i = keyEnd;
    skip();
    if (json[i] !== ":") return null;
    i++;
    skip();
    const end = valueEnd(json, i);
    if (end < 0) return null;
    if (key === name) found = json.slice(i, end);
    i = end;
    skip();
    if (json[i] === ",") i++;
    else if (json[i] !== "}") return null;
  }
}

/** Distinct stored texts, as C# `SetFieldOp.Distinct`: "1" is not 1, and 1.5 is not 1.50. */
function distinct(set: AtlasSet, kind: string, field: string): number {
  const values = new Set<string>();
  for (const n of set.nodes) {
    if (n.kind !== kind) continue;
    for (const r of n.attrRows) {
      const v = rawMember(r.json, field);
      if (v === null || v === "null" || v.startsWith("[") || v.startsWith("{")) continue;
      values.add(v);
    }
  }
  return values.size;
}
/** The sum of a field's array lengths over the attribute rows of a kind's nodes (`SetFieldOp.ArraySum`); a non-array counts 0. */
function arraySum(set: AtlasSet, kind: string, field: string): number {
  let sum = 0;
  for (const n of set.nodes) {
    if (n.kind !== kind) continue;
    for (const r of n.attrRows) {
      const v = r.value?.[field];
      if (Array.isArray(v)) sum += v.length;
    }
  }
  return sum;
}

/** A data model reference (C# `AtlasViews.TableReference`): table to table, counted per edge, self references included. */
function tableReferences(set: AtlasSet): number {
  const kindOf = new Map(set.nodes.map((n) => [n.ref, n.kind]));
  return set.edges.filter((e) => e.kind === "references" && kindOf.get(e.from) === "table" && kindOf.get(e.to) === "table").length;
}

/** The units of a view over its set (D180), equal to C# `AtlasViews.Units`. */
export function cardCounts(view: AtlasViewId, set: AtlasSet): AtlasUnit[] {
  const nodes = (...kinds: string[]) => set.nodes.filter((n) => kinds.includes(n.kind)).length;
  const edges = (kind: string) => set.edges.filter((e) => e.kind === kind).length;
  switch (view) {
    case "project":
      return [
        { unit: "repositories", count: nodes("repo") },
        { unit: "containers", count: nodes("container") },
        { unit: "components", count: nodes("component") },
      ];
    case "dynamic":
      return [
        { unit: "scenarios", count: nodes("scenario") },
        { unit: "steps", count: arraySum(set, "scenario", "steps") },
      ];
    case "data-model":
      return [
        { unit: "tables", count: nodes("table") },
        { unit: "modules", count: distinct(set, "table", "module") },
        { unit: "references", count: tableReferences(set) },
      ];
    case "matrix":
      return [
        { unit: "projects", count: nodes("solution-project", "test-project") },
        { unit: "packages", count: nodes("package") },
        { unit: "references", count: edges("references") },
      ];
    default:
      return [
        { unit: "nodes", count: set.nodes.length },
        { unit: "edges", count: set.edges.length },
      ];
  }
}

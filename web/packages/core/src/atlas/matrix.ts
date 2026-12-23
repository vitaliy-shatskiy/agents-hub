import { byCodeUnit } from "../layout/geometry";
import { packageAttrs, projectAttrs } from "./attrs";
import type { ViewUrl } from "./url";
import type { AtlasSet } from "./views";

export interface MatrixView {
  mode: "projects" | "packages";
  rows: { id: string; label: string; error: boolean }[];
  cols: { id: string; label: string; note?: string; error?: boolean; warning?: boolean }[];
  /** `loop` on a cycle cell: the cycle it closes - its row, its column, the shortest way back, its row again. */
  cells: { row: string; col: string; kind: "direct" | "transitive" | "tests" | "cycle" | "conflict"; loop?: string[] }[];
  chips: { id: "cycles" | "conflicts"; count: number; on: boolean }[];
  /** The left column's reference kinds; a hidden row keeps its count. */
  kinds: { type: MatrixKind; count: number; checked: boolean }[];
  /** The footer counts the whole set under the kind filter, or what is drawn under `only=`. */
  footer: { projects: number; packages: number; dependencies: number; direct: number; transitive: number; conflicts: number; cycles: number; cycleProjects: number };
  capped: { rows: number; cols: number };
}
export type MatrixKind = "direct" | "tests" | "transitive";
/** The filter kind of a cell: a cycle and a version conflict are direct references. */
export const matrixKindOf = (k: MatrixView["cells"][number]["kind"]): MatrixKind => (k === "cycle" || k === "conflict" ? "direct" : k);
export const matrixFooterExtra = (m: MatrixView): Record<string, number> => {
  const f = m.footer;
  const mode: Record<string, number> = m.mode === "packages" ? { packages: f.packages, conflicts: f.conflicts } : { cycles: f.cycles, cycleProjects: f.cycleProjects };
  return { projects: f.projects, dependencies: f.dependencies, direct: f.direct, transitive: f.transitive, ...mode };
};
/** Headers per side (Global Constraints "Caps"). */
export const matrixCap = 200;

function popComponent(stack: string[], onStack: Set<string>, root: string): string[] {
  const comp: string[] = [];
  for (;;) {
    const w = stack.pop() as string;
    onStack.delete(w);
    comp.push(w);
    if (w === root) return comp;
  }
}

/** Strongly connected components of a graph (Tarjan, iterative - no recursion depth limit); ids visited in code-unit order. */
export function stronglyConnected(ids: readonly string[], next: ReadonlyMap<string, readonly string[]>): string[][] {
  const index = new Map<string, number>();
  const low = new Map<string, number>();
  const onStack = new Set<string>();
  const stack: string[] = [];
  const out: string[][] = [];
  let counter = 0;
  for (const root of [...ids].sort(byCodeUnit)) {
    if (index.has(root)) continue;
    const work: { v: string; i: number }[] = [{ v: root, i: 0 }];
    index.set(root, counter);
    low.set(root, counter++);
    stack.push(root);
    onStack.add(root);
    while (work.length > 0) {
      const top = work[work.length - 1] as { v: string; i: number };
      const succ = next.get(top.v) ?? [];
      if (top.i < succ.length) {
        const w = succ[top.i++] as string;
        if (!index.has(w)) {
          index.set(w, counter);
          low.set(w, counter++);
          stack.push(w);
          onStack.add(w);
          work.push({ v: w, i: 0 });
        } else if (onStack.has(w)) low.set(top.v, Math.min(low.get(top.v) as number, index.get(w) as number));
        continue;
      }
      work.pop();
      const parent = work[work.length - 1];
      if (parent) low.set(parent.v, Math.min(low.get(parent.v) as number, low.get(top.v) as number));
      if (low.get(top.v) === index.get(top.v)) out.push(popComponent(stack, onStack, top.v).sort(byCodeUnit));
    }
  }
  return out;
}

type Cell = MatrixView["cells"][number];
/**
 * Projects x projects or projects x packages. A cell is a direct, tests (the row is a test project), transitive, cycle
 * or version-conflict reference. Rows are ordered by their longest reference chain (cycles condensed), at most
 * `matrixCap` per side; `only=` narrows to cycles or conflicts, `hide=` filters kinds.
 */
export function deriveMatrix(set: AtlasSet, url: ViewUrl): MatrixView {
  const mode = url.path[0] === "packages" ? "packages" : "projects";
  const projects = set.nodes.filter((n) => n.kind === "solution-project" || n.kind === "test-project");
  const packages = set.nodes.filter((n) => n.kind === "package");
  const isProject = new Set(projects.map((n) => n.ref));
  const isPackage = new Set(packages.map((n) => n.ref));
  const isTest = new Set(projects.filter((n) => n.kind === "test-project" || (projectAttrs(n.attrs).ok && (projectAttrs(n.attrs) as { value: { test: boolean } }).value.test)).map((n) => n.ref));
  const refsOut = new Map<string, Set<string>>();
  const pkgOut = new Map<string, Set<string>>();
  for (const e of set.edges) {
    if (e.kind !== "references" || !isProject.has(e.from) || e.from === e.to) continue;
    if (isProject.has(e.to)) (refsOut.get(e.from) ?? refsOut.set(e.from, new Set()).get(e.from)!).add(e.to);
    else if (isPackage.has(e.to)) (pkgOut.get(e.from) ?? pkgOut.set(e.from, new Set()).get(e.from)!).add(e.to);
  }
  const ids = projects.map((n) => n.ref).sort(byCodeUnit);
  const next = new Map(ids.map((id) => [id, [...(refsOut.get(id) ?? [])].sort(byCodeUnit)]));
  const comps = stronglyConnected(ids, next);
  const compOf = new Map<string, number>();
  comps.forEach((c, i) => c.forEach((v) => compOf.set(v, i)));
  const cyclic = comps.filter((c) => c.length > 1);
  const onCycle = new Set(cyclic.flat());
  // Tarjan emits components in reverse topological order
  const layerOfComp = new Map<number, number>();
  comps.forEach((c, i) => {
    let layer = 0;
    for (const v of c) for (const w of next.get(v) ?? []) if (compOf.get(w) !== i) layer = Math.max(layer, (layerOfComp.get(compOf.get(w) as number) ?? 0) + 1);
    layerOfComp.set(i, layer);
  });
  const label = new Map(set.nodes.map((n) => [n.ref, n.label]));
  const layer = (id: string) => layerOfComp.get(compOf.get(id) as number) ?? 0;
  const rowOrder = [...ids].sort((a, b) => layer(b) - layer(a) || byCodeUnit(label.get(a) as string, label.get(b) as string) || byCodeUnit(a, b));
  const reach = (from: string): Set<string> => {
    const seen = new Set<string>();
    const todo = [...(next.get(from) ?? [])];
    while (todo.length > 0) {
      const v = todo.pop() as string;
      if (seen.has(v)) continue;
      seen.add(v);
      todo.push(...(next.get(v) ?? []));
    }
    seen.delete(from);
    return seen;
  };
  // versions: the central one and every override that differs
  const conflictOf = new Map<string, { note: string; projects: Set<string> }>();
  const versionNote = new Map<string, string>();
  for (const p of packages) {
    const r = packageAttrs(p.attrs);
    if (!r.ok) continue;
    const central = r.value.version;
    if (central !== null) versionNote.set(p.ref, central);
    const differ = r.value.overrides.filter((o) => o.version !== central);
    if (differ.length > 0 && central !== null) {
      const who = new Set(projects.filter((n) => differ.some((o) => o.project === n.label || o.project === n.key)).map((n) => n.ref));
      conflictOf.set(p.ref, { note: [central, ...[...new Set(differ.map((o) => o.version))].sort(byCodeUnit)].join(" / "), projects: who });
    }
  }
  /** the shortest way back from the column to the row within their component, ids in code-unit order so it is stable */
  const loopOf = (row: string, col: string): string[] => {
    const comp = compOf.get(row);
    const prev = new Map<string, string>();
    const seen = new Set([col]);
    const todo = [col];
    while (todo.length > 0 && !seen.has(row)) {
      const v = todo.shift() as string;
      for (const w of next.get(v) ?? []) {
        if (compOf.get(w) !== comp || seen.has(w)) continue;
        seen.add(w);
        prev.set(w, v);
        todo.push(w);
      }
    }
    const back = [row];
    for (let v = row; v !== col && prev.has(v);) back.push((v = prev.get(v) as string));
    return [row, ...back.reverse()];
  };
  const allCells: Cell[] = [];
  const colOrder = mode === "projects" ? rowOrder : packages.map((n) => n.ref).sort((a, b) => byCodeUnit(label.get(a) as string, label.get(b) as string) || byCodeUnit(a, b));
  for (const row of rowOrder) {
    const reached = reach(row);
    const direct = mode === "projects" ? (refsOut.get(row) ?? new Set<string>()) : (pkgOut.get(row) ?? new Set<string>());
    const transitive = new Set<string>();
    if (mode === "projects") {
      for (const v of reached) if (!direct.has(v)) transitive.add(v);
    } else {
      for (const p of [...reached].flatMap((v) => [...(pkgOut.get(v) ?? [])])) if (!direct.has(p)) transitive.add(p);
    }
    for (const col of colOrder) {
      if (direct.has(col)) {
        const kind: Cell["kind"] =
          mode === "projects" && onCycle.has(row) && compOf.get(row) === compOf.get(col) ? "cycle" : mode === "packages" && conflictOf.get(col)?.projects.has(row) ? "conflict" : mode === "projects" && isTest.has(row) ? "tests" : "direct";
        allCells.push({ row, col, kind, ...(kind === "cycle" ? { loop: loopOf(row, col) } : {}) });
      } else if (transitive.has(col)) allCells.push({ row, col, kind: "transitive" });
    }
  }
  // the reference-kind filter (`hide=`): the rows count every cell of the mode, the footer and the chips what the filter leaves
  const hidden = new Set(url.hide);
  const kindCount = new Map<MatrixKind, number>();
  for (const c of allCells) kindCount.set(matrixKindOf(c.kind), (kindCount.get(matrixKindOf(c.kind)) ?? 0) + 1);
  const kindOrder: readonly MatrixKind[] = mode === "projects" ? ["direct", "tests", "transitive"] : ["direct", "transitive"];
  const kinds = kindOrder.filter((k) => kindCount.has(k)).map((k) => ({ type: k, count: kindCount.get(k) as number, checked: !hidden.has(k) }));
  const cells = allCells.filter((c) => !hidden.has(matrixKindOf(c.kind)));
  // a cycle and a conflict are made of direct references: with those hidden there is none left to count or to narrow to
  const directShown = !hidden.has("direct");
  const conflicts = directShown ? [...conflictOf.values()].filter((c) => c.projects.size > 0).length : 0;
  // a chip belongs to its mode; the other mode's `only=` is ignored
  const chips: MatrixView["chips"] = [];
  if (mode === "projects" && directShown && cyclic.length > 0) chips.push({ id: "cycles", count: cyclic.length, on: url.only === "cycles" });
  if (mode === "packages" && conflicts > 0) chips.push({ id: "conflicts", count: conflicts, on: url.only === "conflicts" });
  const on = chips.find((c) => c.on)?.id ?? null;
  let rows = rowOrder;
  let cols = colOrder;
  let shownCells = cells;
  if (on === "cycles") {
    shownCells = cells.filter((c) => c.kind === "cycle");
    rows = rowOrder.filter((r) => onCycle.has(r));
    cols = colOrder.filter((c) => onCycle.has(c));
  } else if (on === "conflicts") {
    shownCells = cells.filter((c) => c.kind === "conflict");
    const involved = new Set(shownCells.flatMap((c) => [c.row, c.col]));
    rows = rowOrder.filter((r) => involved.has(r));
    cols = colOrder.filter((c) => involved.has(c));
  }
  const keptRows = rows.slice(0, matrixCap);
  const keptCols = cols.slice(0, matrixCap);
  const rowSet = new Set(keptRows);
  const colSet = new Set(keptCols);
  const returned = shownCells.filter((c) => rowSet.has(c.row) && colSet.has(c.col));
  const counted = on === null ? cells : returned;
  const direct = counted.filter((c) => c.kind !== "transitive").length;
  const cycles = directShown ? cyclic.length : 0;
  return {
    mode,
    rows: keptRows.map((id) => ({ id, label: label.get(id) as string, error: mode === "projects" && onCycle.has(id) })),
    cols: keptCols.map((id) => {
      const c = conflictOf.get(id);
      const note = c && c.projects.size > 0 ? c.note : versionNote.get(id);
      return {
        id,
        label: label.get(id) as string,
        ...(note !== undefined ? { note } : {}),
        ...(mode === "projects" && onCycle.has(id) ? { error: true } : {}),
        ...(c && c.projects.size > 0 ? { warning: true } : {}),
      };
    }),
    cells: returned,
    chips,
    kinds,
    footer: {
      projects: on === null ? projects.length : keptRows.length,
      packages: on === null || mode === "projects" ? packages.length : keptCols.length,
      dependencies: counted.length,
      direct,
      transitive: counted.length - direct,
      conflicts,
      cycles,
      cycleProjects: cycles === 0 ? 0 : onCycle.size,
    },
    capped: { rows: rows.length - keptRows.length, cols: cols.length - keptCols.length },
  };
}

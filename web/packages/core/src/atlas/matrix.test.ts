import { describe, expect, it } from "vitest";
import { deriveMatrix } from "./matrix";
import { matrixSet } from "./testing/sets";
import { setOf } from "./testing/build";
import { defaultAtlasUrl } from "./url";
import type { AtlasSet } from "./views";

const url = (mode: string, only: string | null = null) => ({ ...defaultAtlasUrl("matrix"), path: [mode], only });
const P = (name: string, test = false) => `${test ? "test-project" : "solution-project"}:repo/${name}.csproj`;
const cell = (m: ReturnType<typeof deriveMatrix>, row: string, col: string) => m.cells.find((c) => c.row === row && c.col === col)?.kind;

describe("deriveMatrix", () => {
  it("a cycle of 3 marks its cells error and its headers", () => {
    const m = deriveMatrix(matrixSet(), url("projects"));
    expect(m.mode).toBe("projects");
    expect([cell(m, P("A"), P("B")), cell(m, P("B"), P("C")), cell(m, P("C"), P("A"))]).toEqual(["cycle", "cycle", "cycle"]);
    expect(
      m.rows
        .filter((r) => r.error)
        .map((r) => r.label)
        .sort(),
    ).toEqual(["A", "B", "C"]);
    expect(
      m.cols
        .filter((c) => c.error)
        .map((c) => c.label)
        .sort(),
    ).toEqual(["A", "B", "C"]);
    expect(cell(m, P("App"), P("A"))).toBe("direct");
    expect(m.chips.find((c) => c.id === "cycles")?.count).toBe(1);
  });

  it("transitive references beside direct ones; tests-only cells", () => {
    const m = deriveMatrix(matrixSet(), url("projects"));
    expect(cell(m, P("App"), P("B"))).toBe("transitive");
    expect(cell(m, P("App"), P("C"))).toBe("transitive");
    expect(cell(m, P("Tests", true), P("App"))).toBe("tests");
    expect(cell(m, P("Tests", true), P("A"))).toBe("transitive");
    expect(cell(m, P("Lib"), P("A"))).toBeUndefined();
    // a project does not reach itself through its cycle as a cell
    expect(cell(m, P("A"), P("A"))).toBeUndefined();
    const p = deriveMatrix(matrixSet(), url("packages"));
    expect(cell(p, P("App"), "package:Grpc")).toBe("transitive");
    expect(cell(p, P("App"), "package:Json")).toBe("direct");
    expect(cell(p, P("Tests", true), "package:xunit")).toBe("direct");
    // rows by the longest chain below them: the tests first, Lib (nothing below) last
    expect(p.rows.map((r) => r.label)).toEqual(["Tests", "App", "A", "B", "C", "Lib"]);
  });

  it("a version conflict is a warning cell and the header shows both versions", () => {
    const m = deriveMatrix(matrixSet(), url("packages"));
    expect(cell(m, P("B"), "package:Grpc")).toBe("conflict");
    expect(cell(m, P("A"), "package:Grpc")).toBe("direct");
    expect(m.cols.find((c) => c.id === "package:Grpc")).toMatchObject({ label: "Grpc", note: "1.2.0 / 1.3.0", warning: true });
    expect(m.cols.find((c) => c.id === "package:Json")).toEqual({ id: "package:Json", label: "Json", note: "1.0.0" });
    expect(m.chips.find((c) => c.id === "conflicts")?.count).toBe(1);
  });

  it("chips narrow to the rows and columns involved; a chip at 0 disappears with its narrowing (org filter)", () => {
    const cycles = deriveMatrix(matrixSet(), url("projects", "cycles"));
    expect(cycles.chips.find((c) => c.id === "cycles")?.on).toBe(true);
    expect(cycles.rows.map((r) => r.label)).toEqual(["A", "B", "C"]);
    expect(cycles.cols.map((c) => c.label)).toEqual(["A", "B", "C"]);
    const conflicts = deriveMatrix(matrixSet(), url("packages", "conflicts"));
    expect(conflicts.rows.map((r) => r.label)).toEqual(["B"]);
    expect(conflicts.cols.map((c) => c.label)).toEqual(["Grpc"]);
    // the org filter took B out: no cycle, no conflict - both chips gone, and "only=cycles" narrows nothing
    const s = matrixSet();
    const noB: AtlasSet = { ...s, nodes: s.nodes.filter((n) => n.label !== "B"), edges: s.edges.filter((e) => e.from !== P("B") && e.to !== P("B")) };
    const m = deriveMatrix(noB, url("projects", "cycles"));
    expect(m.chips).toEqual([]);
    expect(m.rows).toHaveLength(5);
  });

  it("a chip belongs to its mode: cycles in projects x projects, conflicts in projects x packages; the other mode's chip is ignored", () => {
    const projects = deriveMatrix(matrixSet(), url("projects", "conflicts"));
    expect(projects.chips.map((c) => c.id)).toEqual(["cycles"]);
    expect(projects.rows).toHaveLength(6);
    expect(projects.cols).toHaveLength(6);
    expect(projects.cells).toEqual(deriveMatrix(matrixSet(), url("projects")).cells);
    const packages = deriveMatrix(matrixSet(), url("packages", "cycles"));
    expect(packages.chips.map((c) => c.id)).toEqual(["conflicts"]);
    expect(packages.rows).toHaveLength(6);
    expect(packages.cols.map((c) => c.label)).toEqual(["Grpc", "Json", "xunit"]);
    expect(packages.cells).toEqual(deriveMatrix(matrixSet(), url("packages")).cells);
  });

  it("footer numbers sum", () => {
    for (const mode of ["projects", "packages"]) {
      const m = deriveMatrix(matrixSet(), url(mode));
      expect(m.footer.dependencies, mode).toBe(m.footer.direct + m.footer.transitive);
      expect(m.footer.dependencies, mode).toBe(m.cells.length);
      expect(m.footer.direct, mode).toBe(m.cells.filter((c) => c.kind !== "transitive").length);
      expect([m.footer.projects, m.footer.packages, m.footer.conflicts], mode).toEqual([6, 3, 1]);
    }
  });

  it("packages mode has no tests kind: a test project's own package is a direct reference, so the kinds sum to the cells and hide=direct hides it", () => {
    const p = deriveMatrix(matrixSet(), url("packages"));
    expect(cell(p, P("Tests", true), "package:xunit")).toBe("direct");
    expect(p.kinds.map((k) => k.type)).toEqual(["direct", "transitive"]);
    expect(p.kinds.reduce((n, k) => n + k.count, 0)).toBe(p.cells.length);
    expect(p.kinds.find((k) => k.type === "direct")?.count).toBe(p.footer.direct);
    const hidden = deriveMatrix(matrixSet(), { ...url("packages"), hide: ["direct"] });
    expect(cell(hidden, P("Tests", true), "package:xunit")).toBeUndefined();
    expect(hidden.cells.every((c) => c.kind === "transitive")).toBe(true);
    // between projects a test project's reference stays "tests"
    expect(cell(deriveMatrix(matrixSet(), url("projects")), P("Tests", true), P("App"))).toBe("tests");
  });

  it("under only= the footer counts what is drawn: the kept rows and columns, the returned cells", () => {
    const cycles = deriveMatrix(matrixSet(), url("projects", "cycles"));
    expect(cycles.footer).toMatchObject({ projects: cycles.rows.length, dependencies: cycles.cells.length, direct: 3, transitive: 0 });
    expect([cycles.footer.projects, cycles.footer.dependencies]).toEqual([3, 3]);
    const conflicts = deriveMatrix(matrixSet(), url("packages", "conflicts"));
    expect(conflicts.footer).toMatchObject({ projects: 1, packages: 1, dependencies: 1, direct: 1, transitive: 0, conflicts: 1 });
    // with no narrowing the footer is the whole set's, also past the 200 headers drawn
    expect(deriveMatrix(matrixSet(), url("packages")).footer).toMatchObject({ projects: 6, packages: 3 });
  });

  it("the footer counts the cycles and the projects on them; with the direct references hidden there is none", () => {
    expect(deriveMatrix(matrixSet(), url("projects")).footer).toMatchObject({ cycles: 1, cycleProjects: 3 });
    expect(deriveMatrix(matrixSet(), url("projects", "cycles")).footer).toMatchObject({ cycles: 1, cycleProjects: 3 });
    expect(deriveMatrix(matrixSet(), { ...url("projects"), hide: ["direct"] }).footer).toMatchObject({ cycles: 0, cycleProjects: 0 });
  });

  it("a row header carries the error tone between projects only: a cycle says nothing about a project's packages", () => {
    expect(
      deriveMatrix(matrixSet(), url("projects"))
        .rows.filter((r) => r.error)
        .map((r) => r.label)
        .sort(),
    ).toEqual(["A", "B", "C"]);
    expect(deriveMatrix(matrixSet(), url("packages")).rows.filter((r) => r.error)).toEqual([]);
  });

  it("a cell on a cycle carries its loop: from the row through the column back to the row, the shortest way", () => {
    const m = deriveMatrix(matrixSet(), url("projects"));
    const loop = (row: string, col: string) => m.cells.find((c) => c.row === row && c.col === col)?.loop;
    expect(loop(P("A"), P("B"))).toEqual([P("A"), P("B"), P("C"), P("A")]);
    expect(loop(P("C"), P("A"))).toEqual([P("C"), P("A"), P("B"), P("C")]);
    expect(loop(P("App"), P("A"))).toBeUndefined();
    expect(m.cells.filter((c) => c.kind !== "cycle").every((c) => c.loop === undefined)).toBe(true);
  });

  it("shuffled set, same matrix", () => {
    const s = matrixSet();
    const shuffled: AtlasSet = { ...s, nodes: [...s.nodes].reverse(), edges: [...s.edges].reverse() };
    for (const mode of ["projects", "packages"]) expect(deriveMatrix(shuffled, url(mode))).toEqual(deriveMatrix(s, url(mode)));
  });

  it("200 x 200 headers at most, the rest counted", () => {
    const many = setOf(
      "matrix",
      Array.from({ length: 230 }, (_, i) => ({
        ref: `solution-project:p${String(i).padStart(3, "0")}`,
        kind: "solution-project",
        key: `p${i}`,
        label: `p${String(i).padStart(3, "0")}`,
        work: false,
        unresolved: false,
        attrs: [],
        sourcePath: null,
        line: null,
        projectKeys: [],
      })),
    );
    const m = deriveMatrix(many, url("projects"));
    expect([m.rows.length, m.cols.length]).toEqual([200, 200]);
    expect(m.capped).toEqual({ rows: 30, cols: 30 });
    expect(m.footer.projects).toBe(230);
  });

  it("the reference-kind filter (hide=): rows keep the count they hide; the cells, the footer and the chips count what it leaves", () => {
    const set = matrixSet();
    const url = defaultAtlasUrl("matrix");
    const all = deriveMatrix(set, url);
    expect(all.kinds.map((k) => [k.type, k.checked])).toEqual([
      ["direct", true],
      ["tests", true],
      ["transitive", true],
    ]);
    expect(all.kinds.reduce((n, k) => n + k.count, 0)).toBe(all.footer.dependencies);
    const transitive = all.kinds.find((k) => k.type === "transitive")!.count;
    expect(transitive).toBeGreaterThan(0);

    const m = deriveMatrix(set, { ...url, hide: ["transitive"] });
    expect(m.kinds).toEqual(all.kinds.map((k) => (k.type === "transitive" ? { ...k, checked: false } : k)));
    expect(m.cells.some((c) => c.kind === "transitive")).toBe(false);
    expect(m.cells).toHaveLength(all.cells.length - transitive);
    expect(m.footer).toMatchObject({ dependencies: all.footer.dependencies - transitive, transitive: 0, direct: all.footer.direct });
    expect(m.chips.map((c) => [c.id, c.count])).toEqual([["cycles", 1]]);

    // a cycle is made of direct references: hidden, there is none left to count or to narrow to
    const d = deriveMatrix(set, { ...url, hide: ["direct"], only: "cycles" });
    expect(d.chips).toEqual([]);
    expect(d.cells.some((c) => c.kind === "cycle" || c.kind === "direct")).toBe(false);
    expect(d.rows).toHaveLength(all.rows.length);

    const pk = deriveMatrix(set, { ...url, path: ["packages"], hide: ["direct"] });
    expect(pk.kinds.map((k) => [k.type, k.checked])).toEqual([
      ["direct", false],
      ["transitive", true],
    ]);
    expect(pk.footer.conflicts).toBe(0);
    expect(pk.chips).toEqual([]);
  });
});

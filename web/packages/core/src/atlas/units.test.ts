import { describe, expect, it } from "vitest";
import { cafeSets } from "./testing/cafe";
import { rawEdge, rawNode, row, setOf } from "./testing/build";
import { cardCounts, rawMember } from "./units";
import { atlasViewIds } from "./views";

const count = (units: { unit: string; count: number }[], unit: string) => units.find((u) => u.unit === unit)?.count;

describe("cardCounts", () => {
  it("cardCounts equals the server's units of atlas-cafe-set.json for all 8 views", () => {
    const sets = cafeSets();
    expect(sets.map((s) => s.view)).toEqual([...atlasViewIds]);
    for (const s of sets) expect(cardCounts(s.view, s.set), s.view).toEqual(s.units);
  });

  it("the fixture exercises every unit: cardCounts gives no 0 in any view", () => {
    for (const s of cafeSets()) for (const u of cardCounts(s.view, s.set)) expect(u.count, `${s.view} ${u.unit}`).toBeGreaterThan(0);
  });

  it('modules compare the stored JSON text: "1", 1, 1.5 and 1.50 are four; null, arrays and objects are none', () => {
    const t = (n: number, json: string) => rawNode(`table:t${n}`, { attrs: [row("parser:ef-model", json)] });
    const set = setOf("data-model", [
      t(1, '{"module":"1"}'),
      t(2, '{"module":1}'),
      t(3, '{"module":1.5}'),
      t(4, '{"module":1.50}'),
      t(5, '{"module":1.5}'),
      t(6, '{"module":null}'),
      t(7, '{"module":[1]}'),
      t(8, '{"module":{"a":1}}'),
      t(9, "{}"),
      t(10, "not json"),
    ]);
    expect(cardCounts("data-model", set)).toEqual([
      { unit: "tables", count: 10 },
      { unit: "modules", count: 4 },
      { unit: "references", count: 0 },
    ]);
  });

  it("a module counts from every attribute row of a table, of any origin; a module on another kind does not count", () => {
    const set = setOf(
      "data-model",
      [rawNode("table:a", { attrs: [row("parser:ef-model", { module: "Tasks" }, "a.cs"), row("parser:other", { module: "Memory" }, "b.cs")] }), rawNode("file:x.cs", { attrs: [row("parser:ef-model", { module: "Graph" })] })],
      [rawEdge("1", "table:a", "references", "file:x.cs"), rawEdge("2", "file:x.cs", "implements", "table:a")],
    );
    expect(count(cardCounts("data-model", set), "modules")).toBe(2);
  });

  it("data model references are a table's to a table: a context file's edge to its snapshot and a table's to a file are none", () => {
    const set = setOf(
      "data-model",
      [rawNode("table:a"), rawNode("table:b"), rawNode("file:ctx.cs"), rawNode("file:snap.cs")],
      [
        rawEdge("1", "table:a", "references", "table:b"),
        rawEdge("2", "table:a", "references", "table:a"),
        rawEdge("3", "file:ctx.cs", "references", "file:snap.cs"),
        rawEdge("4", "table:b", "references", "file:snap.cs"),
        rawEdge("5", "file:snap.cs", "implements", "table:a"),
      ],
    );
    // independent of cardCounts: the edges the data model's canvas can draw, both ends tables
    const drawn = set.edges.filter((e) => e.kind === "references" && e.from.startsWith("table:") && e.to.startsWith("table:")).length;
    expect(drawn).toBe(2);
    expect(count(cardCounts("data-model", set), "references")).toBe(drawn);
  });

  it("steps add up the steps arrays of every scenario row; a steps object counts 0", () => {
    const set = setOf("dynamic", [
      rawNode("scenario:a", { attrs: [row("parser:scenarios", { steps: [1, 2, 3] }), row("parser:x", { steps: [1] }, "b")] }),
      rawNode("scenario:b", { attrs: [row("parser:scenarios", { steps: {} })] }),
      rawNode("file:c", { attrs: [row("parser:scenarios", { steps: [1, 2] })] }),
    ]);
    expect(cardCounts("dynamic", set)).toEqual([
      { unit: "scenarios", count: 2 },
      { unit: "steps", count: 4 },
    ]);
  });

  it("project counts repositories, containers and components; matrix solution and test projects, packages and references", () => {
    const project = setOf("project", [rawNode("repo:r"), rawNode("container:c"), rawNode("component:a"), rawNode("component:b"), rawNode("rpc:x")]);
    expect(cardCounts("project", project)).toEqual([
      { unit: "repositories", count: 1 },
      { unit: "containers", count: 1 },
      { unit: "components", count: 2 },
    ]);
    const matrix = setOf(
      "matrix",
      [rawNode("solution-project:a"), rawNode("test-project:b"), rawNode("package:p")],
      [rawEdge("1", "solution-project:a", "references", "package:p"), rawEdge("2", "test-project:b", "implements", "solution-project:a")],
    );
    expect(cardCounts("matrix", matrix)).toEqual([
      { unit: "projects", count: 2 },
      { unit: "packages", count: 1 },
      { unit: "references", count: 1 },
    ]);
  });
});

describe("rawMember", () => {
  it("reads a member's stored spelling, skipping strings, escapes and nested values; the last of a repeated name", () => {
    expect(rawMember('{"a":{"module":9},"s":"\\"module\\":2","module":1.50}', "module")).toBe("1.50");
    expect(rawMember('{"module":"x\\u0041"}', "module")).toBe('"x\\u0041"');
    expect(rawMember('{"module":1,"module":true}', "module")).toBe("true");
    expect(rawMember(' { "module" : -2e3 } ', "module")).toBe("-2e3");
    expect(rawMember('{"m":1}', "module")).toBeNull();
    expect(rawMember("[1]", "module")).toBeNull();
    expect(rawMember('{"module":', "module")).toBeNull();
  });
});

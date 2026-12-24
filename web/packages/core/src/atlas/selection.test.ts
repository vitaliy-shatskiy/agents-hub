import { describe, expect, it } from "vitest";
import { changed, dropStale, hitTarget, holderOf, layoutStamp, moved, nothingDrawn, reach, resolveSelection, staleKeys, type AtlasDrawn, type Known } from "./selection";
import { defaultAtlasUrl, type AtlasUrl } from "./url";

const known: Known = (ref) => (ref === "skill:a" || ref === "stack:real-node" ? "yes" : ref === "skill:far" ? "reading" : "no");
const drawn: AtlasDrawn = { nodes: [], stacks: ["stack:kind:skill"], rows: ["App", "A"], cols: ["A", "Grpc"], steps: [1, 2, 3] };
const sel = (o: Partial<Pick<AtlasUrl, "node" | "row" | "col" | "step">>, d: AtlasDrawn | null = drawn) => resolveSelection({ node: null, row: null, col: null, step: null, ...o }, known, d);

describe("a narrowing (only=) drops the selected node on every view, as the frame does", () => {
  it("node gone, a cell gone, a step kept - whatever the view", () => {
    for (const view of ["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"] as const) {
      const from = { ...defaultAtlasUrl(view), node: "skill:a", row: "App", col: "A", step: 2, steps: 40 };
      const next = changed(from, "narrow", { only: "uncited" });
      expect([next.only, next.node, next.row, next.col], view).toEqual(["uncited", null, null, null]);
      expect([next.step, next.steps], view).toEqual([2, 40]);
      // and clearing the narrowing is a narrowing too; a write that selects with it keeps what it selects
      expect(changed({ ...from, only: "uncited" }, "narrow", { only: null }).node, view).toBeNull();
      expect(changed(from, "narrow", { only: "uncited", node: "skill:b" }).node, view).toBe("skill:b");
    }
  });
});

describe("resolveSelection: the one resolver", () => {
  it("names what is drawn, or nothing", () => {
    const cases: [string, Partial<AtlasUrl>, unknown][] = [
      ["nothing in the URL", {}, null],
      ["a node of the set", { node: "skill:a" }, { kind: "node", ref: "skill:a", reading: false }],
      ["a node being read alone", { node: "skill:far" }, { kind: "node", ref: "skill:far", reading: true }],
      ["a node nothing knows", { node: "skill:gone" }, null],
      ["a stack the level draws", { node: "stack:kind:skill" }, { kind: "stack", id: "stack:kind:skill" }],
      ["a stack that is not drawn", { node: "stack:kind:rule" }, null],
      ["a node whose ref starts like a stack", { node: "stack:real-node" }, { kind: "node", ref: "stack:real-node", reading: false }],
      ["a cell", { row: "App", col: "Grpc" }, { kind: "cell", row: "App", col: "Grpc" }],
      ["a row line", { row: "App" }, { kind: "cell", row: "App", col: null }],
      ["a column line", { col: "Grpc" }, { kind: "cell", row: null, col: "Grpc" }],
      ["a cell with an unknown row", { row: "Gone", col: "Grpc" }, null],
      ["a cell with an unknown column", { row: "App", col: "Gone" }, null],
      ["an unknown row", { row: "Gone" }, null],
      ["a step", { step: 2 }, { kind: "step", n: 2 }],
      ["a step past the end", { step: 500 }, null],
      ["a stale node over a real cell", { node: "stack:gone", row: "A", col: "A" }, { kind: "cell", row: "A", col: "A" }],
    ];
    for (const [name, url, want] of cases) expect(sel(url), name).toEqual(want);
  });

  it("before the view says what it draws, only a node is selected; with nothing drawn, nothing of the view's own", () => {
    for (const d of [null, nothingDrawn]) {
      expect(sel({ node: "skill:a" }, d)).toEqual({ kind: "node", ref: "skill:a", reading: false });
      expect(sel({ node: "stack:kind:skill" }, d)).toBeNull();
      expect(sel({ row: "App", col: "A" }, d)).toBeNull();
      expect(sel({ step: 1 }, d)).toBeNull();
    }
  });

  it("staleKeys: what names nothing, never what is still being read or not yet drawn; dropStale clears it from the next write", () => {
    const u = (o: Partial<AtlasUrl>): AtlasUrl => ({ ...defaultAtlasUrl("matrix"), ...o });
    expect(staleKeys(u({ node: "skill:gone", row: "Gone", step: 500 }), known, drawn)).toEqual({ node: true, cell: true, step: true });
    expect(staleKeys(u({ node: "skill:a", row: "App", col: "A", step: 3 }), known, drawn)).toEqual({ node: false, cell: false, step: false });
    expect(staleKeys(u({ node: "skill:far" }), known, drawn).node).toBe(false);
    expect(staleKeys(u({ node: "stack:kind:rule", row: "Gone", step: 9 }), known, null)).toEqual({ node: false, cell: false, step: false });
    expect(staleKeys(u({ node: "stack:kind:rule" }), known, drawn).node).toBe(true);

    const url = u({ node: "stack:kind:rule", row: "Gone", col: "A", step: 500 });
    const all = { node: true, cell: true, step: true };
    // a write that carries the stale keys over loses them; one that sets a key keeps what it set
    expect(dropStale(url, { ...url, zoom: "far" }, all)).toEqual({ ...url, zoom: "far", node: null, row: null, col: null, step: null });
    expect(dropStale(url, { ...url, node: "skill:a", step: 2 }, all)).toEqual({ ...url, node: "skill:a", step: 2, row: null, col: null });
    const same = { ...url, zoom: "far" as const };
    expect(dropStale(url, same, { node: false, cell: false, step: false })).toBe(same);
  });
});

describe("holderOf: the set that holds a ref", () => {
  const now = { nodes: [{ ref: "skill:a" }, { ref: "file:x" }] };
  const then = { nodes: [{ ref: "skill:a" }, { ref: "skill:gone" }, { ref: "file:x" }] };
  it("the set now; the set then for a node removed since, marked removed; neither: null", () => {
    expect(holderOf("skill:a", now, then)).toEqual({ set: now, removed: false });
    expect(holderOf("skill:gone", now, then)).toEqual({ set: then, removed: true });
    expect(holderOf("skill:gone", now, then)?.set).toBe(then);
    expect(holderOf("skill:nowhere", now, then)).toBeNull();
  });
  it("without the set then (no diff: the union is not drawn) a removed node is held by nothing; before the set now is read, by nothing", () => {
    expect(holderOf("skill:gone", now, null)).toBeNull();
    expect(holderOf("skill:a", null, null)).toBeNull();
    // the set now not read yet, the set then is: nothing is known to be removed
    expect(holderOf("skill:a", null, then)).toBeNull();
    expect(holderOf("skill:gone", null, then)).toBeNull();
  });
});

describe("changed: what a change keeps of the selection (the rule, in one place)", () => {
  const at = (view: AtlasUrl["view"], o: Partial<AtlasUrl> = {}): AtlasUrl => ({ ...defaultAtlasUrl(view), ...o });
  it("zoom keeps a node and drops a stack", () => {
    expect(changed(at("landscape", { node: "skill:a" }), "zoom", { zoom: "middle" })).toMatchObject({ zoom: "middle", node: "skill:a" });
    expect(changed(at("landscape", { node: "stack:kind:skill" }), "zoom", { zoom: "middle" })).toMatchObject({ zoom: "middle", node: null });
    expect(changed(at("deployment", { node: "stack:kind:directory" }), "zoom", { zoom: "far" }).node).toBeNull();
  });
  it("a path change drops the project's node, a cell and a step; the data model keeps its table", () => {
    expect(changed(at("project", { path: ["k", "container"], node: "container:hub" }), "path", { path: ["k", "context"] })).toMatchObject({ path: ["k", "context"], node: null });
    expect(changed(at("data-model", { node: "table:t" }), "path", { path: ["Tasks"] })).toMatchObject({ path: ["Tasks"], node: "table:t" });
    expect(changed(at("matrix", { row: "App", col: "A", node: "package:x" }), "path", { path: ["packages"] })).toMatchObject({ row: null, col: null, node: "package:x" });
    expect(changed(at("dynamic", { path: ["push"], step: 30, steps: 40 }), "path", { path: ["refresh"] })).toMatchObject({ path: ["refresh"], step: null, steps: null });
    expect(changed(at("data-model", { node: "stack:x" }), "path", { path: [] }).node).toBeNull();
  });
  it("a narrowing drops a cell and a node everywhere; a filter keeps all but a stack", () => {
    expect(changed(at("matrix", { row: "App", col: "A" }), "narrow", { only: "cycles" })).toMatchObject({ only: "cycles", row: null, col: null });
    expect(changed(at("deployment", { node: "service:x" }), "narrow", { only: "mismatch" }).node).toBeNull();
    expect(changed(at("decisions", { node: "decision:D1" }), "narrow", { only: "uncited" }).node).toBeNull();
    expect(changed(at("decisions", { node: "stack:area:Graph" }), "narrow", { only: "uncited" }).node).toBeNull();
    expect(changed(at("matrix", { row: "App", col: "A", node: "package:x" }), "filter", { hide: ["tests"] })).toMatchObject({ row: "App", col: "A", node: "package:x", hide: ["tests"] });
    expect(changed(at("landscape", { node: "stack:kind:skill" }), "filter", { hide: ["skill"] }).node).toBeNull();
  });
  it("a key the writer sets itself is kept as set", () => {
    expect(changed(at("data-model", { node: "table:a" }), "path", { path: ["Tasks"], node: "table:b" }).node).toBe("table:b");
    expect(changed(at("project", { path: ["k", "container"], node: "container:hub" }), "path", { path: ["k", "context"], node: "system:k" }).node).toBe("system:k");
  });
  it("layoutStamp is the URL without its selection: selecting changes nothing that is drawn", () => {
    const u = at("landscape", { zoom: "middle", hide: ["file"] });
    const selected: AtlasUrl = { ...u, node: "skill:a", row: "r", col: "c", step: 3 };
    expect(layoutStamp(selected)).toBe(layoutStamp(u));
    expect(layoutStamp({ ...u, zoom: "near" })).not.toBe(layoutStamp(u));
  });
});

describe("reach, hitTarget, moved: what a control of the frame may select", () => {
  const known: Known = (ref) => (ref === "skill:drawn" ? "yes" : ref === "skill:soon" ? "reading" : "no");
  it("a node the view draws is a place to select; one the set holds that is not drawn is none, with its reason - unless a change reveals it", () => {
    expect(reach("skill:drawn", known, true, "hidden")).toMatchObject({ target: { at: "here", node: "skill:drawn", reveal: null }, why: null });
    expect(reach("file:x", known, true, "hidden")).toEqual({ target: null, why: "hidden" });
    expect(reach("component:x", known, true, "level")).toEqual({ target: null, why: "level" });
    expect(reach("table:t", known, true, "level", { path: ["Tasks"] })).toMatchObject({ target: { at: "here", node: "table:t", reveal: { path: ["Tasks"] } }, why: null });
    // the view has not said what it draws: no live control yet
    expect(reach("skill:soon", known, true, "hidden", { path: ["Tasks"] })).toEqual({ target: null, why: "reading" });
    // past the cap (the set does not hold it): selected, it is read alone
    expect(reach("skill:far", known, false, "hidden")).toMatchObject({ target: { at: "here", node: "skill:far", reveal: null } });
  });
  it("a hit opens what its view selects by; a hit the view cannot show opens it with nothing selected", () => {
    const hit = (ref: string, kind: string, more: object = {}) => ({ ref, kind, key: ref.slice(ref.indexOf(":") + 1), ...more });
    expect(hitTarget("matrix", hit("solution-project:repo/A.csproj", "solution-project"))).toMatchObject({ at: "view", view: "matrix", path: [], node: null, row: "solution-project:repo/A.csproj", step: null });
    expect(hitTarget("matrix", hit("test-project:repo/T.csproj", "test-project"))).toMatchObject({ row: "test-project:repo/T.csproj" });
    expect(hitTarget("matrix", hit("package:P", "package"))).toMatchObject({ view: "matrix", path: [], node: null, row: null, step: null });
    expect(hitTarget("dynamic", hit("scenario:push", "scenario"))).toMatchObject({ view: "dynamic", path: ["push"], node: null, row: null, step: null });
    expect(hitTarget("dynamic", hit("rpc:Tasks/Add", "rpc", { scenario: "push", step: 3 }))).toMatchObject({ path: ["push"], step: 3, node: null });
    expect(hitTarget("dynamic", hit("rpc:Tasks/Add", "rpc", { scenario: "push", step: 0 }))).toMatchObject({ path: ["push"], step: null });
    expect(hitTarget("dynamic", hit("rpc:Tasks/Add", "rpc"))).toMatchObject({ path: [], step: null, node: null });
    expect(hitTarget("dynamic", hit("scenario:..", "scenario"))).toMatchObject({ path: [], step: null });
    expect(hitTarget("landscape", hit("skill:s3", "skill"))).toMatchObject({ view: "landscape", path: [], node: "skill:s3", row: null, step: null });
    expect(hitTarget("data-model", hit("table:t", "table"))).toMatchObject({ node: "table:t" });
    expect(hitTarget("data-model", hit("file:x", "file"))).toMatchObject({ node: null });
    expect(hitTarget("project", hit("container:hub", "container"))).toMatchObject({ view: "project", path: [], node: null });
  });
  it("moved: the frame's own change carries the selection by the one rule and never spells it", () => {
    const at: AtlasUrl = { ...defaultAtlasUrl("landscape"), node: "skill:a" };
    expect(moved(at, "zoom", { zoom: "near" })).toEqual({ ...at, zoom: "near" });
    expect(moved(at, "narrow", { only: "x" })).toEqual({ ...at, only: "x", node: null });
    expect(moved(at, null, { q: "brew" })).toEqual({ ...at, q: "brew" });
    expect(moved({ ...defaultAtlasUrl("matrix"), row: "r", col: "c" }, "path", { path: ["packages"] })).toMatchObject({ path: ["packages"], row: null, col: null });
  });
});

import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen } from "@testing-library/react";
import { useEffect, useMemo, useRef, useState } from "react";
import { nothingDrawn, type AtlasDrawn } from "@agentshub/core/atlas/selection";
import type { AtlasSet } from "@agentshub/core/atlas/views";
import { useDrawn } from "./views/viewHooks";
import { afterEach, describe, expect, it, vi } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { cafeSets } from "@agentshub/core/atlas/testing/sets";
import { rawEdge, rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import { defaultAtlasUrl, formatAtlasUrl, parseAtlasUrl, type AtlasUrl } from "@agentshub/core/atlas/url";
import { deriveLandscape, kindTitle, landscapeBands } from "@agentshub/core/atlas/landscape";
import { layoutBands, type BandLayoutInput } from "@agentshub/core/layout/bands";
import { AtlasFrame, type AtlasFrameProps } from "./AtlasFrame";
import type { AtlasCanvasProps, AtlasGenerationRow, AtlasHomeData } from "./types";

vi.mock("../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });

const at = "2026-10-10T12:05:00Z";
const home: AtlasHomeData = {
  cards: cafeSets().map(({ view, units }) => ({ view, units, capped: false, generatedAt: at, stale: null })),
  generation: null,
  readAt: at,
};

function frame(o: Partial<AtlasFrameProps> = {}) {
  const onUrl = vi.fn();
  const copy = vi.fn((_: string) => Promise.resolve());
  const props: AtlasFrameProps = {
    url: defaultAtlasUrl(),
    home,
    set: null,
    then: null,
    loading: false,
    error: null,
    measure: null,
    viewport: { width: 1200, height: 800 },
    onUrl,
    onRefresh: vi.fn(),
    regenerated: 0,
    copy,
    origin: window.location.origin,
    ...o,
  };
  const r = render(<AtlasFrame {...props} />);
  return { ...r, onUrl, copy, props };
}

const key = (k: string) => fireEvent.keyDown(window, { key: k });

afterEach(() => vi.restoreAllMocks());

describe("AtlasFrame", () => {
  it("a node with the source-changed mark fills the inspector's Check section with its file and time", () => {
    const changedAt = "2026-10-10T09:30:00Z";
    const set = setOf(
      "landscape",
      [rawNode("skill:brew", { sourcePath: "C:/home/skills/brew/SKILL.md", line: 3, sourceChanged: { path: "C:/home/skills/brew/SKILL.md", at: changedAt } }), rawNode("file:C:/home/run.ps1")],
      [rawEdge("e1", "skill:brew", "references", "file:C:/home/run.ps1")],
    );
    const { container } = frame({ url: { ...defaultAtlasUrl("landscape"), node: "skill:brew" }, set });

    const inspector = container.querySelector(".ah-inspector")!;
    expect(inspector.querySelector("[data-check]")!.textContent).toContain(t("atlasFrame.checkText", { path: "C:/home/skills/brew/SKILL.md", at: formatDateTime(new Date(changedAt)) }));
    expect(inspector.querySelector("[data-source]")!.textContent).toContain("C:/home/skills/brew/SKILL.md:3");
    expect(inspector.querySelector("[data-full-name]")!.textContent).toBe("brew");
    expect([...inspector.querySelectorAll("[data-connections] .ah-links__row")].map((r) => r.getAttribute("title"))).toEqual(["file:C:/home/run.ps1"]);
    const other = frame({ url: { ...defaultAtlasUrl("landscape"), node: "file:C:/home/run.ps1" }, set });
    expect(other.container.querySelector(".ah-inspector [data-check]")).toBeNull();
  });

  it("a connection row selects the other node (replaced)", () => {
    const set = setOf("landscape", [rawNode("skill:a"), rawNode("file:b")], [rawEdge("e1", "skill:a", "references", "file:b")]);
    const url: AtlasUrl = { ...defaultAtlasUrl("landscape"), node: "skill:a" };
    const { container, onUrl } = frame({ url, set });
    fireEvent.click(container.querySelector("[data-connections] .ah-links__row")!);
    expect(onUrl).toHaveBeenCalledWith({ ...url, node: "file:b" }, false);
  });

  it("the Activity lists generations of the scope with its counts", () => {
    const rows: AtlasGenerationRow[] = [
      { id: "g2", at, by: "refresh", slots: 1, added: 5, removed: 1, dropped: 0, attrsChanged: 1, problems: 1, notes: 2, counted: true },
      { id: "g1", at, by: "push", slots: 0, added: 0, removed: 0, dropped: 0, attrsChanged: 0, problems: 0, notes: 0, counted: false },
    ];
    const more = vi.fn();
    const { container } = frame({ generations: { rows, hasMore: true, loading: false, more } });

    const items = [...container.querySelectorAll<HTMLElement>("[data-activity] [data-generation]")];
    expect(items.map((i) => i.dataset.generation)).toEqual(["g2", "g1"]);
    expect(items[0]!.querySelector("[data-counts]")!.textContent).toBe(
      [t("atlasFrame.slots.one", { count: "1" }), t("atlasFrame.edgesChanged", { added: "5", removed: "1" }), t("atlasFrame.dropped", { count: "0" }), t("atlasFrame.attrs.one", { count: "1" })].join(" · "),
    );
    expect(items[0]!.querySelector("[data-run]")!.textContent).toBe(`${t("atlasFrame.problems.one", { count: "1" })} · ${t("atlasFrame.notes.other", { count: "2" })}`);
    expect(items[0]!.textContent).toContain(t("atlasFrame.by.refresh"));
    expect(items[1]!.querySelector("[data-counts]")!.textContent).toBe(t("atlasFrame.activityNotCounted"));
    expect(container.textContent).not.toMatch(/\b1 (slots|problems|notes|attributes)\b/);
    fireEvent.click([...container.querySelectorAll("button")].find((b) => b.textContent === t("atlasFrame.activityMore"))!);
    expect(more).toHaveBeenCalledOnce();
  });

  it("G then L opens the landscape; G then A home", () => {
    const fromHome = frame({ url: { ...defaultAtlasUrl(), org: "WORK" } });
    key("g");
    key("l");
    expect(fromHome.onUrl).toHaveBeenCalledWith({ ...defaultAtlasUrl("landscape"), org: "WORK" }, true);
    fromHome.unmount();

    const fromView = frame({ url: defaultAtlasUrl("hooks"), set: cafeSets().find((s) => s.view === "hooks")!.set });
    key("G");
    key("A");
    expect(fromView.onUrl).toHaveBeenCalledWith(defaultAtlasUrl(), true);
    fromView.onUrl.mockClear();
    key("l");
    key("g");
    key("q");
    key("l");
    expect(fromView.onUrl).not.toHaveBeenCalled();
  });

  it("G then L by the physical keys in a Cyrillic layout (п then д)", () => {
    const f = frame({ url: { ...defaultAtlasUrl(), org: "WORK" } });
    fireEvent.keyDown(window, { key: "п", code: "KeyG" });
    fireEvent.keyDown(window, { key: "д", code: "KeyL" });
    expect(f.onUrl).toHaveBeenCalledWith({ ...defaultAtlasUrl("landscape"), org: "WORK" }, true);
  });

  it("the link button copies formatAtlasUrl(url)", async () => {
    const url: AtlasUrl = { ...defaultAtlasUrl("data-model"), path: ["memory"], node: "table:facts", hideEdges: ["implements"], project: "DEMO" };
    const { container, copy } = frame({ url, set: cafeSets().find((s) => s.view === "data-model")!.set });
    await actAsync(() => fireEvent.click(container.querySelector("[data-atlas-link]")!));
    expect(copy).toHaveBeenCalledWith(`${window.location.origin}${formatAtlasUrl(url)}`);
    expect(formatAtlasUrl(url)).toBe("/atlas/data-model/memory?table=table:facts&hideEdges=implements&project=DEMO");
  });

  it("URL -> frame -> URL is identity for every view (fixture sets)", async () => {
    for (const { view, set } of cafeSets()) {
      const node = set.nodes[0]?.ref ?? null;
      const url: AtlasUrl = { ...defaultAtlasUrl(view), node, zoom: "middle", project: "DEMO" };
      const href = formatAtlasUrl(url);
      const parsed = parseAtlasUrl(href.split("?")[0]!, href.includes("?") ? `?${href.split("?")[1]}` : "");
      const { container, onUrl, copy, unmount } = frame({ url: parsed, set });
      expect(onUrl, view).not.toHaveBeenCalled();
      await actAsync(() => fireEvent.click(container.querySelector("[data-atlas-link]")!));
      expect(copy, view).toHaveBeenCalledWith(`${window.location.origin}${href}`);
      expect(parsed, view).toEqual(url);
      unmount();
    }
  });

  it("a regenerated event shows the pill and changes nothing else", () => {
    const set = cafeSets().find((s) => s.view === "landscape")!.set;
    const url = defaultAtlasUrl("landscape");
    const { container, rerender, onUrl, props } = frame({ url, set });
    const before = container.querySelector(".ah-atlas__body")!.innerHTML;
    const footer = container.querySelector("[data-atlas-footer]")!.textContent;
    expect(container.querySelector("[data-regenerated]")).toBeNull();

    rerender(<AtlasFrame {...props} regenerated={1} />);

    const pill = container.querySelector("[data-regenerated]")!;
    expect(pill.textContent).toBe(t("atlasFrame.regeneratedRefresh"));
    expect(pill.querySelector(".ah-icon")!.innerHTML.trim()).not.toBe("");
    expect(container.querySelector(".ah-atlas__body")!.innerHTML).toBe(before);
    expect(container.querySelector("[data-atlas-footer]")!.textContent).toBe(footer);
    expect(onUrl).not.toHaveBeenCalled();
    fireEvent.click(pill);
    expect(props.onRefresh).toHaveBeenCalledOnce();
  });

  it("Backspace goes up one step: a project level to its key, a view to home", () => {
    const project = frame({ url: { ...defaultAtlasUrl("project"), path: ["agents-hub", "component", "core"] } });
    key("Backspace");
    expect(project.onUrl).toHaveBeenLastCalledWith({ ...defaultAtlasUrl("project"), path: ["agents-hub", "component"] }, true);
    project.unmount();
    const atLevel = frame({ url: { ...defaultAtlasUrl("project"), path: ["agents-hub", "container"] } });
    key("Backspace");
    expect(atLevel.onUrl).toHaveBeenLastCalledWith({ ...defaultAtlasUrl("project"), path: ["agents-hub"] }, true);
    key("3");
    expect(atLevel.onUrl).toHaveBeenLastCalledWith({ ...defaultAtlasUrl("project"), path: ["agents-hub", "component"] }, true);
    atLevel.unmount();
    const view = frame({ url: defaultAtlasUrl("matrix") });
    key("Backspace");
    expect(view.onUrl).toHaveBeenLastCalledWith(defaultAtlasUrl(), true);
  });

  it("a canvas view's filters: node kinds on the landscape only, edge kinds on every canvas, unchecked rows keep their counts", () => {
    const set = setOf("landscape", [rawNode("skill:a"), rawNode("skill:b"), rawNode("file:c")], [rawEdge("1", "skill:a", "runs", "file:c"), rawEdge("2", "skill:b", "references", "file:c")]);
    const url: AtlasUrl = { ...defaultAtlasUrl("landscape"), hideEdges: ["runs"] };
    const { container, onUrl } = frame({ url, set });
    const nodeRows = [...container.querySelectorAll<HTMLInputElement>("[data-filter='nodes'] input")].map((i) => [i.dataset.kind, i.checked]);
    const edgeRows = [...container.querySelectorAll<HTMLInputElement>("[data-filter='edges'] input")].map((i) => [i.dataset.kind, i.checked]);
    expect(nodeRows).toEqual(landscapeBands.flat().map((k) => [k, true]));
    expect(edgeRows).toEqual([
      ["references", true],
      ["runs", false],
    ]);
    expect(container.querySelector("[data-badge='edges']")!.textContent).toBe("1");
    fireEvent.click(container.querySelector("[data-filter='edges'] input[data-kind='runs']")!);
    expect(onUrl).toHaveBeenCalledWith({ ...url, hideEdges: [] }, false);
    const matrix = frame({ url: defaultAtlasUrl("matrix"), set: cafeSets().find((s) => s.view === "matrix")!.set });
    expect(matrix.container.querySelector("[data-filter]")).toBeNull();
  });

  it("a canvas's toolbar items show in the toolbar while its view is open, and leave with it (D16)", () => {
    function Fake(p: AtlasCanvasProps) {
      useEffect(() => {
        p.onToolbar(<span data-fake-cap="">{p.url.view}</span>);
        return () => p.onToolbar(null);
      }, []);
      return <div data-fake-canvas="" />;
    }
    const set = cafeSets().find((s) => s.view === "landscape")!.set;
    const { container, rerender, props } = frame({ url: defaultAtlasUrl("landscape"), set, canvases: { landscape: Fake } });
    expect(container.querySelector(".ah-atlas__toolbar [data-fake-cap]")!.textContent).toBe("landscape");
    expect(container.querySelector("[data-fake-canvas]")).not.toBeNull();

    rerender(<AtlasFrame {...props} url={defaultAtlasUrl("hooks")} set={cafeSets().find((s) => s.view === "hooks")!.set} />);
    expect(container.querySelector("[data-fake-cap]")).toBeNull();
  });

  it("the badge equals the checked rows when a hidden node kind drops edges: the sidebar shows the view's filters (D18)", () => {
    const set = setOf(
      "landscape",
      [rawNode("skill:a"), rawNode("skill:b"), rawNode("claude-md:c"), rawNode("rule:r")],
      [rawEdge("1", "skill:a", "runs", "claude-md:c"), rawEdge("2", "skill:b", "references", "claude-md:c"), rawEdge("3", "skill:a", "references", "rule:r")],
    );
    const url: AtlasUrl = { ...defaultAtlasUrl("landscape"), zoom: "near", hide: ["claude-md"] };
    const canvas = deriveLandscape(set, url, { viewport: { width: 1200, height: 800 }, diff: null });
    const drawn = layoutBands(canvas.input as BandLayoutInput).counts;
    function View(p: AtlasCanvasProps) {
      useEffect(() => {
        p.onFilters?.({ nodes: canvas.nodeRows, edges: canvas.edgeRows });
        return () => p.onFilters?.(null);
      }, []);
      return null;
    }
    const { container, onUrl } = frame({ url, set, canvases: { landscape: View } });

    const badge = (b: string) => Number(container.querySelector(`[data-badge='${b}']`)!.textContent);
    const checked = (b: string) => [...container.querySelectorAll<HTMLInputElement>(`[data-filter='${b}'] input`)].filter((i) => i.checked).reduce((n, i) => n + Number(i.dataset.count), 0);
    expect([badge("edges"), checked("edges"), drawn.edges.total]).toEqual([1, 1, 1]);
    expect([badge("nodes"), checked("nodes")]).toEqual([drawn.nodes.total, drawn.nodes.total]);
    expect(container.querySelector<HTMLInputElement>("[data-filter='nodes'] input[data-kind='claude-md']")!.dataset.count).toBe("1");
    fireEvent.click(container.querySelector("[data-filter='nodes'] input[data-kind='claude-md']")!);
    expect(onUrl).toHaveBeenCalledWith({ ...url, hide: [] }, false);
  });

  it("a view's own filter group writes its URL key: hideStates lists, effects signs (D18)", () => {
    function View(p: AtlasCanvasProps) {
      useEffect(() => {
        p.onFilters?.({
          groups: [
            {
              id: "states",
              title: { key: "atlas.footer.totals", args: {} },
              key: "hideStates",
              rows: [
                { type: "in-code", count: 2, checked: true },
                { type: "superseded", count: 1, checked: false },
              ],
            },
            { id: "effects", title: { key: "atlas.footer.totals", args: {} }, key: "effects", rows: [{ type: "deny", count: 3, checked: true }] },
          ],
        });
      }, []);
      return null;
    }
    const url: AtlasUrl = { ...defaultAtlasUrl("decisions"), hideStates: ["superseded"] };
    const { container, onUrl } = frame({ url, set: setOf("decisions", [rawNode("decision:D1")]), canvases: { decisions: View } });
    expect(container.querySelector("[data-badge='states']")!.textContent).toBe("2");
    fireEvent.click(container.querySelector("[data-filter='states'] input[data-kind='superseded']")!);
    expect(onUrl).toHaveBeenLastCalledWith({ ...url, hideStates: [] }, false);
    fireEvent.click(container.querySelector("[data-filter='states'] input[data-kind='in-code']")!);
    expect(onUrl).toHaveBeenLastCalledWith({ ...url, hideStates: ["superseded", "in-code"] }, false);
    fireEvent.click(container.querySelector("[data-filter='effects'] input[data-kind='deny']")!);
    expect(onUrl).toHaveBeenLastCalledWith({ ...url, effects: ["-deny"] }, false);
    expect(container.querySelector("[data-filter='nodes']")).toBeNull();
  });

  it("a view's inspector part shows below the selected node's details, alone while no node is selected, and only while its view is open (D20)", () => {
    function View(p: AtlasCanvasProps) {
      useEffect(() => {
        p.onInspector?.(
          <button type="button" data-open-in="">
            open
          </button>,
        );
        return () => p.onInspector?.(null);
      }, []);
      return null;
    }
    const set = setOf("data-model", [rawNode("table:a"), rawNode("table:b")], [rawEdge("1", "table:a", "references", "table:b")]);
    const url: AtlasUrl = { ...defaultAtlasUrl("data-model"), node: "table:a" };
    const { container, rerender, props } = frame({ url, set, canvases: { "data-model": View } });
    const part = container.querySelector(".ah-inspector + [data-view-inspector] [data-open-in], [data-view-inspector] [data-open-in]");
    expect(part).not.toBeNull();
    const order = [...container.querySelectorAll(".ah-inspector, [data-view-inspector]")].map((x) => (x.hasAttribute("data-view-inspector") ? "view" : "details"));
    expect(order).toEqual(["details", "view"]);
    rerender(<AtlasFrame {...props} url={{ ...url, node: null }} />);
    expect(container.querySelector("[data-view-inspector] [data-open-in]")).not.toBeNull();
    expect(container.querySelector(".ah-atlas__right .ah-inspector")).toBeNull();
    rerender(<AtlasFrame {...props} url={{ ...defaultAtlasUrl("hooks"), node: "hook:x" }} set={setOf("hooks", [rawNode("hook:x")])} />);
    expect(container.querySelector("[data-open-in]")).toBeNull();
  });

  it("the inspector shows a Skeleton while the set loads, and a node outside the capped set from its own read", () => {
    const url: AtlasUrl = { ...defaultAtlasUrl("landscape"), node: "skill:far" };
    const loading = frame({ url, set: null, loading: true });
    expect(loading.container.querySelector(".ah-atlas__right .ah-skeleton")).not.toBeNull();

    const set = setOf("landscape", [rawNode("skill:a")], []);
    const reading = frame({ url, set, nodeLoading: true });
    expect(reading.container.querySelector(".ah-atlas__right .ah-skeleton")).not.toBeNull();

    const nodeSet = setOf("landscape", [rawNode("skill:far"), rawNode("file:b")], [rawEdge("e1", "skill:far", "references", "file:b")]);
    const read = frame({ url, set, nodeSet });
    expect(read.container.querySelector(".ah-atlas__right [data-full-name]")!.textContent).toBe("far");
    expect([...read.container.querySelectorAll(".ah-atlas__right [data-connections] .ah-links__row")].map((r) => r.getAttribute("title"))).toEqual(["file:b"]);
  });

  it("the fallback Node kinds rows are the landscape's thirteen kinds, titled, zero counts kept; no Other row", () => {
    const set = setOf("landscape", [rawNode("skill:a"), rawNode("skill:b"), rawNode("weird:c")], []);
    const { container } = frame({ url: defaultAtlasUrl("landscape"), set });
    const rows = [...container.querySelectorAll<HTMLElement>("[data-filter='nodes'] .ah-atlas__row")];
    const kinds = landscapeBands.flat();
    expect(rows.map((r) => r.querySelector("input")!.dataset.kind)).toEqual(kinds);
    expect(rows.map((r) => r.querySelector(".ah-atlas__row-word")!.textContent)).toEqual(kinds.map(kindTitle));
    expect(rows.map((r) => Number(r.querySelector("input")!.dataset.count))).toEqual(kinds.map((k) => (k === "skill" ? 2 : 0)));
  });

  it("the right column is the Tasks column: a column SplitPane sized second, each island collapsible, an overlay at 1280 px and below", () => {
    const wide = frame();
    const right = wide.container.querySelector(".ah-atlas__right")!;
    expect(right.querySelector(".ah-split.ah-split--column")).not.toBeNull();
    expect(right.querySelector(".ah-split__pane--second .ah-island")!.getAttribute("aria-label")).toBe(t("atlasFrame.activity"));
    expect(right.querySelectorAll(".ah-island__header--toggle")).toHaveLength(2);
    expect(right.classList.contains("ah-overlay")).toBe(false);
    wide.unmount();

    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1280 });
    try {
      const narrow = frame();
      expect(narrow.container.querySelector(".ah-atlas__right")).toBeNull();
      narrow.unmount();
      const set = setOf("landscape", [rawNode("skill:a")], []);
      const selected = frame({ url: { ...defaultAtlasUrl("landscape"), node: "skill:a" }, set });
      expect(selected.container.querySelector(".ah-atlas__right")!.classList.contains("ah-overlay")).toBe(true);
    } finally {
      Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
    }
  });

  it("the Activity shows a Skeleton while its first page loads and a Banner when the read failed", () => {
    const more = vi.fn();
    const activity = (c: HTMLElement) => c.querySelector(".ah-atlas__right .ah-split__pane--second")!;
    const loading = frame({ generations: { rows: [], hasMore: false, loading: true, more } });
    expect(activity(loading.container).querySelector(".ah-skeleton")).not.toBeNull();
    expect(activity(loading.container).textContent).not.toContain(t("atlasFrame.activityEmpty"));

    const failed = frame({ generations: { rows: [], hasMore: false, loading: false, error: "refused", more } });
    expect(activity(failed.container).querySelector(".ah-banner")!.textContent).toContain(t("atlasFrame.activityFailed", { reason: "refused" }));
    expect(activity(failed.container).querySelector(".ah-skeleton")).toBeNull();
  });

  it("the regenerated pill sits in the canvas host under the error Banner, not over it", () => {
    const { container } = frame({ regenerated: 1, error: "refused" });
    const pill = container.querySelector("[data-regenerated]")!;
    const host = pill.parentElement!;
    expect(host.classList.contains("ah-atlas__stage")).toBe(true);
    expect(host.querySelector(":scope > .ah-atlas__body")).not.toBeNull();
    expect(host.querySelector(".ah-banner")).toBeNull();
    expect(host.previousElementSibling!.classList.contains("ah-banner")).toBe(true);
    expect(pill.textContent).toBe(t("atlasFrame.regeneratedRefresh"));
    expect(pill.querySelector(".ah-icon")!.innerHTML.trim()).not.toBe("");
  });

  it("a canvas's size report reaches the frame's onViewport (D26)", () => {
    function Fake(p: AtlasCanvasProps) {
      useEffect(() => p.onViewport?.({ width: 811, height: 507 }), []);
      return <div data-fake-canvas="" />;
    }
    const onViewport = vi.fn();
    const set = cafeSets().find((s) => s.view === "landscape")!.set;
    frame({ url: defaultAtlasUrl("landscape"), set, canvases: { landscape: Fake }, onViewport });
    expect(onViewport).toHaveBeenCalledWith({ width: 811, height: 507 });
  });

  it("a selected '+N more' stack (node=stack:<group>) shows the view's part alone: it is no node of the set", () => {
    function Fake(p: AtlasCanvasProps) {
      useEffect(() => {
        p.onInspector(<div data-fake-stack="">+8 more in Skills</div>);
        p.onDrawn?.({ nodes: [], stacks: ["stack:kind:skill"], rows: [], cols: [], steps: [] });
        return () => p.onInspector(null);
      }, []);
      return <div data-fake-canvas="" />;
    }
    const set = setOf("landscape", [rawNode("skill:a")], []);
    const { container } = frame({ url: { ...defaultAtlasUrl("landscape"), node: "stack:kind:skill" }, set, canvases: { landscape: Fake } });
    const right = container.querySelector(".ah-atlas__right")!;
    expect(right.querySelector("[data-fake-stack]")!.textContent).toBe("+8 more in Skills");
    expect(right.textContent).not.toContain(t("atlasFrame.nothingSelected"));
    expect(right.querySelector("[data-full-name]")).toBeNull();
  });

  it("the inspector shows the open view's part while no node is selected - a matrix cell, a scenario step - and 'nothing selected' without one", () => {
    function Fake(p: AtlasCanvasProps) {
      const row = p.selection?.kind === "cell" ? p.selection.row : null;
      useEffect(() => {
        p.onInspector(row ? <div data-fake-cell="">{row}</div> : null);
        p.onDrawn?.({ nodes: [], stacks: [], rows: ["App"], cols: [], steps: [] });
        return () => p.onInspector(null);
      }, [row]);
      return <div data-fake-canvas="" />;
    }
    const set = cafeSets().find((s) => s.view === "matrix")!.set;
    const none = frame({ url: defaultAtlasUrl("matrix"), set, canvases: { matrix: Fake } });
    expect(none.container.querySelector(".ah-atlas__right")!.textContent).toContain(t("atlasFrame.nothingSelected"));
    none.unmount();
    const some = frame({ url: { ...defaultAtlasUrl("matrix"), row: "App" }, set, canvases: { matrix: Fake } });
    const right = some.container.querySelector(".ah-atlas__right")!;
    expect(right.querySelector("[data-view-inspector] [data-fake-cell]")!.textContent).toBe("App");
    expect(right.textContent).not.toContain(t("atlasFrame.nothingSelected"));
  });

  it("at 1280 px the overlay opens for a resolved selection or a view's part, and for nothing else: not for a stale key, not for a node still being read", () => {
    function Fake(p: AtlasCanvasProps) {
      const row = p.selection?.kind === "cell" ? p.selection.row : null;
      useEffect(() => {
        p.onInspector(row === "App" ? <div data-fake-cell="">{row}</div> : null);
        p.onDrawn?.({ nodes: ["solution-project:App"], stacks: ["stack:kind:skill"], rows: ["App"], cols: [], steps: [3] });
        return () => p.onInspector(null);
      }, [row]);
      return <div data-fake-canvas="" />;
    }
    const set = setOf("matrix", [rawNode("solution-project:App"), rawNode("solution-project:NotDrawn")], []);
    const at = (o: Partial<AtlasUrl>, more: Partial<AtlasFrameProps> = {}) => {
      const f = frame({ url: { ...defaultAtlasUrl("matrix"), ...o }, set, canvases: { matrix: Fake }, ...more });
      const right = f.container.querySelector(".ah-atlas__right");
      const open = right !== null && right.classList.contains("ah-overlay");
      const text = right?.textContent ?? "";
      f.unmount();
      return { open, text };
    };
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1280 });
    try {
      expect(at({ row: "App" })).toMatchObject({ open: true, text: expect.stringContaining("App") as unknown });
      expect(at({ node: "solution-project:App" }).open).toBe(true);
      expect(at({ node: "stack:kind:skill" }).open).toBe(true);
      expect(at({ step: 3 }).open).toBe(true);
      for (const stale of [{ row: "Gone" }, { col: "Gone" }, { step: 4 }, { node: "stack:kind:gone" }, { node: "solution-project:Gone" }, { node: "solution-project:NotDrawn" }, {}])
        expect(at(stale), JSON.stringify(stale)).toEqual({ open: false, text: "" });
      expect(at({ node: "solution-project:Far" }, { nodeLoading: true }).open).toBe(false);
    } finally {
      Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
    }
  });
});

describe("AtlasFrame: the selection in a view of the past, 'what changed since'", () => {
  const query = "?zoom=near&asof=2026-10-10T12:00:00Z&diff=1";
  const now = setOf("landscape", [rawNode("skill:s00")], []);
  const then = setOf("landscape", [rawNode("skill:s00"), rawNode("skill:s13")], []);
  /** Reports what it draws as the views do (`useDrawn`). `union`: draws the sets now and then; `back`: clicks Back
   * to now from a passive effect of the commit after the report. */
  const canvasOf = (union: boolean, back = false) =>
    function Fake(p: AtlasCanvasProps) {
      const told = useRef(false);
      const clicked = useRef(false);
      const past = union ? p.then : null;
      const drawn = useMemo((): AtlasDrawn => ({ ...nothingDrawn, nodes: [...p.set.nodes, ...(past?.nodes ?? [])].map((n) => n.ref) }), [p.set, past]);
      // Declared before `useDrawn` so it runs first, in the commit after the one that reported.
      useEffect(() => {
        if (!back || !told.current || clicked.current) return;
        clicked.current = true;
        screen.getByRole("button", { name: t("atlasAsof.banner.back") }).click();
      });
      useDrawn(p, drawn);
      useEffect(() => {
        told.current = true;
      }, []);
      return <div data-fake-canvas="" />;
    };
  function mount(node: string, canvas: ReturnType<typeof canvasOf>, thenAtStart: boolean) {
    const writes: AtlasUrl[] = [];
    const arrive = { now: () => undefined as void };
    function Screen() {
      const [url, setUrl] = useState(() => parseAtlasUrl("/atlas/landscape", `${query}&node=${node}`));
      const [held, setHeld] = useState<AtlasSet | null>(thenAtStart ? then : null);
      arrive.now = () => setHeld(then);
      return (
        <AtlasFrame
          url={url}
          home={home}
          set={now}
          then={held}
          loading={false}
          error={null}
          measure={null}
          viewport={{ width: 1200, height: 800 }}
          onUrl={(next) => {
            writes.push(next);
            setUrl(next);
          }}
          onRefresh={() => undefined}
          regenerated={0}
          canvases={{ landscape: canvas }}
        />
      );
    }
    const r = render(<Screen />);
    const selected = () => r.container.querySelector(".ah-atlas__right")?.getAttribute("data-selected");
    return { ...r, writes, selected, arrive: () => act(() => arrive.now()) };
  }
  const union = canvasOf(true);
  const nowOnly = canvasOf(false);

  it("a node removed since stays selected when the set then arrives after the set now: no write, never told stale from a drawing made without the set then", () => {
    const m = mount("skill:s13", union, false);
    expect(m.writes).toEqual([]);
    m.arrive();
    expect(m.writes).toEqual([]);
    expect(m.selected()).toBe("node:skill:s13");
    expect(m.container.querySelector("[data-removed]")).not.toBeNull();
  });

  it("a node neither set holds (deleted) still leaves the address, once both sets are read and the view has drawn them - the moment and the mode stay", () => {
    for (const canvas of [union, nowOnly]) {
      const m = mount("skill:nowhere", canvas, false);
      expect(m.writes).toEqual([]);
      m.arrive();
      expect(m.writes).toHaveLength(1);
      expect(m.writes[0]).toMatchObject({ node: null, asOf: "2026-10-10T12:00:00Z", diff: true, view: "landscape" });
      m.unmount();
    }
  });

  it("the cleanup of a stale key runs in the commit that found it: Back to now clicked right after that commit leaves no asof/diff in the address", () => {
    const m = mount("skill:nowhere", canvasOf(true, true), true);
    expect(m.writes.length).toBeGreaterThanOrEqual(1);
    const last = m.writes[m.writes.length - 1] as AtlasUrl;
    expect(last).toMatchObject({ asOf: null, diff: false, node: null, view: "landscape" });
    expect(m.container.querySelector("[data-atlas-asof]")).toBeNull();
  });
});

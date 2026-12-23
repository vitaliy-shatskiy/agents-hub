// @vitest-environment jsdom
import { act, fireEvent, render } from "@testing-library/react";
import type { ComponentType, ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AtlasFooterPart } from "@agentshub/core/atlas/footer";
import { landscapeBands } from "@agentshub/core/atlas/landscape";
import { rawEdge, rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import { relatedHooks } from "@agentshub/core/atlas/hooks";
import { cafeSets, decisionsSet, hooksSet } from "@agentshub/core/atlas/testing/sets";
import { defaultAtlasUrl, formatAtlasUrl, type AtlasUrl } from "@agentshub/core/atlas/url";
import type { AtlasSet } from "@agentshub/core/atlas/views";
import { t } from "@agentshub/core/i18n/t";
import type { AtlasCanvasProps, AtlasFilters } from "../types";
import { DecisionsView } from "./DecisionsView";
import { HooksView } from "./HooksView";
import { LandscapeView } from "./LandscapeView";
import { DeploymentView } from "./DeploymentView";
import { atlasKeyHere, nearest } from "./canvasStage";
import { applyWrite, isStackRef, type AtlasSelected } from "@agentshub/core/atlas/selection";
import { viewUrl } from "@agentshub/core/atlas/url";

function mount(View: ComponentType<AtlasCanvasProps>, set: AtlasSet, url: AtlasUrl, viewport = { width: 1600, height: 900 }) {
  const got: { footer: readonly AtlasFooterPart[]; toolbar: ReactNode; filters: AtlasFilters | null; inspector: ReactNode } = { footer: [], toolbar: null, filters: null, inspector: null };
  const onUrl = vi.fn<(url: ReturnType<typeof applyWrite>, push?: boolean) => void>();
  // The frame's side: the whole address is held here; the view gets its part, and its writes are applied to the
  // whole.
  let whole = url;
  const selectionOf = (u: AtlasUrl): AtlasSelected | null => (u.node === null ? null : isStackRef(u.node) ? { kind: "stack", id: u.node } : { kind: "node", ref: u.node, reading: false });
  const props: AtlasCanvasProps = {
    url: viewUrl(url),
    selection: selectionOf(url),
    set,
    then: null,
    measure: () => 40,
    viewport,
    onUrl: (w, push) => (push === undefined ? onUrl(applyWrite(whole, w)) : onUrl(applyWrite(whole, w), push)),
    onFooter: (p) => void (got.footer = p),
    onToolbar: (n) => void (got.toolbar = n),
    onFilters: (f) => void (got.filters = f),
    onInspector: (n) => void (got.inspector = n),
    onViewport: vi.fn(),
  };
  const r = render(<View {...props} />);
  const part = (c: ReactNode) => {
    const x = render(<div>{c}</div>);
    return x;
  };
  return {
    ...r,
    onUrl,
    props,
    got,
    nodes: () => [...r.container.querySelectorAll<HTMLElement>("[data-node]")],
    node: (id: string) => [...r.container.querySelectorAll<HTMLElement>("[data-node]")].find((n) => n.dataset.node === id)!,
    toolbar: () => part(got.toolbar),
    inspector: () => part(got.inspector),
    setUrl: (next: AtlasUrl) => {
      whole = next;
      r.rerender(<View {...props} url={viewUrl(next)} selection={selectionOf(next)} />);
    },
  };
}
type Mounted = ReturnType<typeof mount>;

const checked = (rows: AtlasFilters["nodes"]) => (rows ?? []).filter((r) => r.checked).reduce((n, r) => n + r.count, 0);
const footerNodes = (m: Mounted) => Number(m.got.footer.find((p) => p.key.startsWith("atlas.footer.nodes"))!.args.count);
const footerEdges = (m: Mounted) => Number(m.got.footer.find((p) => p.key.startsWith("atlas.footer.edges"))!.args.count);
const drawnAndStacked = (m: Mounted) => m.nodes().reduce((n, el) => n + (el.dataset.count === undefined ? 1 : Number(el.dataset.count)), 0);
const places = (m: Mounted) => m.nodes().map((el) => [el.dataset.node, el.style.left, el.style.top, el.style.width, el.style.height].join(" "));

/** For nodes footer = badge = checked rows = drawn + stacked; for edges footer = checked rows. */
function countsAgree(m: Mounted) {
  const rows = checked(m.got.filters!.nodes);
  expect(rows).toBeGreaterThan(0);
  expect(footerNodes(m)).toBe(rows);
  expect(drawnAndStacked(m)).toBe(rows);
  expect(footerEdges(m)).toBe(checked(m.got.filters!.edges));
}

const changed = { path: "C:/home/skills/x/SKILL.md", at: "2026-10-10T09:30:00Z" };
const longName = "a-rule-with-a-very-long-name-that-cannot-fit-the-node-box";
const longFile = "a-very-long-file-name-of-a-script.config.json";
/** Ten skills, five with a changed source; a long rule name and file name; two edges from brew. */
const land = () =>
  setOf(
    "landscape",
    [...Array.from({ length: 10 }, (_, i) => rawNode(`skill:s${i}`, i < 5 ? { sourceChanged: changed } : {})), rawNode("skill:brew"), rawNode(`rule:${longName}`), rawNode(`config:${longFile}`)],
    [rawEdge("e1", "skill:brew", "references", `config:${longFile}`), rawEdge("e2", "skill:brew", "implements", `rule:${longName}`)],
  );

describe("LandscapeView", () => {
  it("footer = badge = checked rows = drawn + stacked, at every level and with a kind hidden", () => {
    const set = cafeSets().find((s) => s.view === "landscape")!.set;
    for (const zoom of ["far", "middle", "near"] as const) {
      const m = mount(LandscapeView, set, { ...defaultAtlasUrl("landscape"), zoom });
      countsAgree(m);
      m.unmount();
    }
    const hidden = mount(LandscapeView, land(), { ...defaultAtlasUrl("landscape"), hide: ["rule"] });
    countsAgree(hidden);
    expect(hidden.got.filters!.nodes!.find((r) => r.type === "rule")).toMatchObject({ count: 1, checked: false });
  });

  it("Far draws 3 per group and a '+N more' stack; Enter on a stack zooms in", () => {
    const url = { ...defaultAtlasUrl("landscape"), zoom: "far" as const };
    const m = mount(LandscapeView, land(), url);
    const skills = m.nodes().filter((n) => n.dataset.node!.startsWith("skill:"));
    expect(skills).toHaveLength(3);
    const stack = m.nodes().find((n) => n.dataset.count !== undefined)!;
    expect(stack.dataset.count).toBe("8");
    fireEvent.keyDown(stack, { key: "Enter" });
    expect(m.onUrl).toHaveBeenCalledWith({ ...url, zoom: "middle" });
  });

  it("a source-changed node is drawn with the amber frame and the time icon; a stack holding flagged nodes says so in the warning tone", () => {
    const m = mount(LandscapeView, land(), { ...defaultAtlasUrl("landscape"), zoom: "far" });
    const drawn = m.nodes().filter((n) => n.dataset.node!.startsWith("skill:"));
    for (const n of drawn) {
      expect(n.classList.contains("ah-node--warning"), n.dataset.node).toBe(true);
      expect(n.querySelector(`[aria-label="${t("atlasMaps.legend.changed")}"]`), n.dataset.node).not.toBeNull();
    }
    const stack = m.nodes().find((n) => n.dataset.count !== undefined)!;
    expect(stack.querySelector(".ah-node__title")!.textContent).toBe("+8 more · 2 flagged");
    expect(stack.classList.contains("ah-node--warning")).toBe(true);
    m.unmount();

    const plain = mount(
      LandscapeView,
      setOf(
        "landscape",
        Array.from({ length: 10 }, (_, i) => rawNode(`skill:s${i}`)),
      ),
      { ...defaultAtlasUrl("landscape"), zoom: "far" },
    );
    const other = plain.nodes().find((n) => n.dataset.count !== undefined)!;
    expect(other.querySelector(".ah-node__title")!.textContent).toBe("+7 more");
    expect(other.classList.contains("ah-node--warning")).toBe(false);
    expect(plain.nodes().some((n) => n.classList.contains("ah-node--warning"))).toBe(false);
  });

  it("a long node name is cut at the end, a file name in the middle, the tooltip holds the full text", () => {
    const m = mount(LandscapeView, land(), { ...defaultAtlasUrl("landscape"), zoom: "near" });
    const rule = m.node(`rule:${longName}`);
    expect(rule.querySelector(".ah-node__title")!.textContent).toBe(longName);
    expect(rule.querySelector(".ah-node__title--mid")).toBeNull();
    expect(rule.title).toContain(longName);
    const file = m.node(`config:${longFile}`);
    const mid = file.querySelector(".ah-node__title--mid")!;
    expect([...mid.children].map((c) => c.textContent)).toEqual([longFile.slice(0, -10), longFile.slice(-10)]);
    expect(file.title).toContain(longFile);
  });

  it("cap line: 'showing 2 of 2 edges'; selected 'showing 2 of 2 edges of brew'", () => {
    const url = { ...defaultAtlasUrl("landscape"), zoom: "near" as const };
    const m = mount(LandscapeView, land(), url);
    const bar = m.toolbar();
    expect(bar.container.querySelector("[data-atlas-cap]")!.textContent).toBe("showing 2 of 2 edges");
    bar.unmount();
    m.setUrl({ ...url, node: "skill:brew" });
    expect(m.toolbar().container.querySelector("[data-atlas-cap]")!.textContent).toBe("showing 2 of 2 edges of brew");
  });

  it("selection goes to the URL, moves no node and changes no count", () => {
    const url = { ...defaultAtlasUrl("landscape"), zoom: "near" as const };
    const m = mount(LandscapeView, land(), url);
    const before = places(m);
    const footer = JSON.stringify(m.got.footer);
    fireEvent.click(m.node("skill:brew"));
    expect(m.onUrl).toHaveBeenCalledWith({ ...url, node: "skill:brew" });

    m.setUrl({ ...url, node: "skill:brew" });
    expect(m.node("skill:brew").getAttribute("aria-pressed")).toBe("true");
    expect(places(m)).toEqual(before);
    expect(JSON.stringify(m.got.footer)).toBe(footer);
    countsAgree(m);
  });
});

describe("DecisionsView", () => {
  const url = { ...defaultAtlasUrl("decisions"), zoom: "near" as const };

  it("footer = badge = checked rows = drawn + stacked; the left column filters by state", () => {
    const m = mount(DecisionsView, decisionsSet(), url);
    countsAgree(m);
    const states = m.got.filters!.groups!.find((g) => g.id === "states")!;
    expect(states.key).toBe("hideStates");
    expect(states.rows.map((r) => [r.type, r.count, r.checked])).toEqual([
      ["in-code", 7, true],
      ["amended", 1, true],
      ["superseded", 1, true],
    ]);
    m.unmount();

    const hidden = mount(DecisionsView, decisionsSet(), { ...url, hideStates: ["superseded"] });
    countsAgree(hidden);
    expect(hidden.nodes().some((n) => n.dataset.node === "decision:repo@D2")).toBe(false);
    expect(hidden.got.filters!.groups![0]!.rows.find((r) => r.type === "superseded")).toMatchObject({ count: 1, checked: false });
  });

  it("the uncited and cites-superseded chips leave only those", () => {
    const m = mount(DecisionsView, decisionsSet(), url);
    const bar = m.toolbar();
    const chips = [...bar.container.querySelectorAll<HTMLButtonElement>(".ah-atlas__chips button")];
    expect(chips.map((c) => [c.textContent, c.getAttribute("aria-pressed")])).toEqual([
      ["Uncited 5", "false"],
      ["Cites superseded 1", "false"],
    ]);
    fireEvent.click(chips[0]!);
    expect(m.onUrl).toHaveBeenCalledWith({ ...url, only: "uncited" });
    bar.unmount();

    m.setUrl({ ...url, only: "uncited" });
    expect(
      m
        .nodes()
        .map((n) => n.dataset.node)
        .sort(),
    ).toEqual(["D10", "D11", "D12", "D13", "D14"].map((d) => `decision:repo@${d}`));
    countsAgree(m);
    const on = m.toolbar();
    const pressed = on.container.querySelector<HTMLButtonElement>(".ah-atlas__chips button[aria-pressed='true']")!;
    fireEvent.click(pressed);
    expect(m.onUrl).toHaveBeenLastCalledWith({ ...url, only: null });
    on.unmount();

    m.setUrl({ ...url, only: "cites-superseded" });
    expect(m.nodes().map((n) => n.dataset.node)).toEqual(["file:repo/docs/notes.md"]);
  });

  it("flags carry their icons; a superseded decision names its successor on the node and in the inspector; an amended one is tagged", () => {
    const m = mount(DecisionsView, decisionsSet(), url);
    expect(m.node("decision:repo@D10").querySelector(`[aria-label="${t("atlasMaps.legend.uncited")}"]`)).not.toBeNull();
    const notes = m.node("file:repo/docs/notes.md");
    expect(notes.querySelector(`[aria-label="cites the superseded D2"]`)).not.toBeNull();
    expect(notes.classList.contains("ah-node--warning")).toBe(false);
    const d2 = m.node("decision:repo@D2");
    expect(d2.classList.contains("ah-node--struck")).toBe(true);
    expect(d2.title).toContain("superseded, by D5");
    expect(d2.getAttribute("aria-label")).toContain("no longer in force, superseded by D5");
    expect(m.node("decision:repo@D1").classList.contains("ah-node--struck")).toBe(false);
    expect(m.container.querySelector(".ah-atlas__legend")!.textContent).toContain(t("atlasMaps.legend.superseded"));
    expect(m.node("decision:repo@D6").textContent).toContain(t("atlas.decisions.amended"));
    expect(m.got.inspector).toBeNull();

    m.setUrl({ ...url, node: "decision:repo@D2" });
    expect(m.inspector().container.querySelector("[data-successor] .ah-chip")!.textContent).toBe("superseded by D5");
    expect(m.inspector().container.querySelector("[data-successor] [data-state]")!.textContent).toContain("superseded, by D5");
    m.setUrl({ ...url, node: "decision:repo@D1" });
    expect(m.got.inspector).toBeNull();
  });

  it("selection moves no node and changes no count", () => {
    const m = mount(DecisionsView, decisionsSet(), url);
    const before = places(m);
    const footer = JSON.stringify(m.got.footer);
    m.setUrl({ ...url, node: "decision:repo@D1" });
    expect(places(m)).toEqual(before);
    expect(JSON.stringify(m.got.footer)).toBe(footer);
    expect(m.toolbar().container.querySelector("[data-atlas-cap]")!.textContent).toMatch(/^showing \d+ of \d+ edges? of D1$/);
  });
});

describe("HooksView", () => {
  const url = { ...defaultAtlasUrl("hooks"), zoom: "near" as const };
  const hookOf = (name: string) => `hook:${name}`;

  it("footer = badge = checked rows = drawn + stacked; filters Effects and Implementation; hooks numbered in firing order", () => {
    const m = mount(HooksView, hooksSet(), url);
    countsAgree(m);
    expect(m.got.filters!.groups!.map((g) => [g.id, g.key])).toEqual([
      ["effects", "effects"],
      ["impl", "impl"],
    ]);
    expect(m.node(hookOf("PreToolUse:git-guard")).querySelector(".ah-node__title")!.textContent).toBe("git-guard");
    m.unmount();

    const narrowed = mount(HooksView, hooksSet(), { ...url, effects: ["-deny"] });
    countsAgree(narrowed);
    expect(narrowed.nodes().some((n) => n.dataset.node === hookOf("PreToolUse:kettle"))).toBe(false);
  });

  it("no Minimap and a one-way scroll", () => {
    const m = mount(HooksView, hooksSet(), url);
    expect(m.container.querySelector("[data-atlas-canvas]")!.classList.contains("ah-atlas__canvas--y")).toBe(true);
    expect(m.container.querySelector(".ah-minimap")).toBeNull();
  });

  it("selecting a hook dims the hooks that share no rule with it", () => {
    const m = mount(HooksView, hooksSet(), { ...url, node: hookOf("PreToolUse:git-guard") });
    const dimmed = (name: string) => m.node(hookOf(name)).classList.contains("ah-node--dimmed");
    expect(dimmed("PreToolUse:git-guard")).toBe(false);
    expect(dimmed("PreToolUse:kettle")).toBe(false);
    for (const other of ["PreToolUse:steam", "PreToolUse:cup-check", "Stop:lint", "SessionStart:hello"]) expect(dimmed(other), other).toBe(true);
  });

  it("selection moves no node and changes no count", () => {
    const m = mount(HooksView, hooksSet(), url);
    const before = places(m);
    const footer = JSON.stringify(m.got.footer);
    m.setUrl({ ...url, node: hookOf("PreToolUse:git-guard") });
    expect(places(m)).toEqual(before);
    expect(JSON.stringify(m.got.footer)).toBe(footer);
  });

  it("Enter on a hook opens /atlas/landscape?node=<ref> (pushed), from the node and from the inspector", () => {
    const scoped = { ...url, project: "DEMO" };
    const m = mount(HooksView, hooksSet(), scoped);
    const ref = hookOf("PreToolUse:git-guard");
    fireEvent.keyDown(m.node(ref), { key: "Enter" });
    const [next, push] = m.onUrl.mock.calls.at(-1)!;
    expect(next).toEqual({ ...defaultAtlasUrl("landscape"), node: ref, project: "DEMO" });
    expect(push).toBe(true);
    expect(formatAtlasUrl(next)).toBe(`/atlas/landscape?node=${ref}&project=DEMO`);

    m.onUrl.mockClear();
    m.setUrl({ ...scoped, node: ref });
    fireEvent.click(m.inspector().container.querySelector("[data-open-landscape]")!);
    expect(m.onUrl).toHaveBeenCalledWith({ ...defaultAtlasUrl("landscape"), node: ref, project: "DEMO" }, true);
    m.onUrl.mockClear();
    fireEvent.keyDown(m.node("rule:clean-cups"), { key: "Enter" });
    expect(m.onUrl).not.toHaveBeenCalled();
  });
});

/** jsdom lays nothing out; the returned function restores the size. */
function sized(width: number, height: number) {
  Object.defineProperty(HTMLElement.prototype, "clientWidth", { configurable: true, get: () => width });
  Object.defineProperty(HTMLElement.prototype, "clientHeight", { configurable: true, get: () => height });
  const scrollTo = vi.fn();
  (HTMLElement.prototype as unknown as { scrollTo: unknown }).scrollTo = scrollTo;
  return {
    scrollTo,
    restore() {
      delete (HTMLElement.prototype as unknown as Record<string, unknown>).clientWidth;
      delete (HTMLElement.prototype as unknown as Record<string, unknown>).clientHeight;
      delete (HTMLElement.prototype as unknown as Record<string, unknown>).scrollTo;
    },
  };
}
const px = (s: string) => Number(s.replace("px", ""));

afterEach(() => vi.useRealTimers());

describe("the maps on a laid-out canvas", () => {
  it("a resize of the canvas is reported again (ResizeObserver); the hook pipeline wraps to the width it is given", () => {
    const observers: (() => void)[] = [];
    class FakeResizeObserver {
      constructor(private readonly on: () => void) {
        observers.push(() => this.on());
      }
      observe() {}
      disconnect() {}
    }
    vi.stubGlobal("ResizeObserver", FakeResizeObserver);
    let s = sized(800, 600);
    try {
      const m = mount(LandscapeView, land(), defaultAtlasUrl("landscape"));
      expect(m.props.onViewport).toHaveBeenLastCalledWith({ width: 800, height: 600 });
      s.restore();
      s = sized(500, 400);
      act(() => observers.forEach((f) => f()));
      expect(m.props.onViewport).toHaveBeenLastCalledWith({ width: 500, height: 400 });
    } finally {
      s.restore();
      vi.unstubAllGlobals();
    }

    const hook = (i: number) => rawNode(`hook:PreToolUse:h${String(i).padStart(2, "0")}`, { label: `h${i}` });
    const set = setOf(
      "hooks",
      Array.from({ length: 12 }, (_, i) => hook(i)),
    );
    const rows = (width: number) => {
      const m = mount(HooksView, set, { ...defaultAtlasUrl("hooks"), zoom: "near" }, { width, height: 900 });
      const tops = new Set(m.nodes().map((n) => n.style.top)).size;
      const wide = Math.max(...m.nodes().map((n) => px(n.style.left) + px(n.style.width)));
      m.unmount();
      return { tops, wide };
    };
    const [narrow, broad] = [rows(700), rows(2400)];
    expect(narrow.tops).toBeGreaterThan(broad.tops);
    expect(narrow.wide).toBeLessThanOrEqual(700);
  });
  it("the landscape draws a Minimap, the hook pipeline none", () => {
    const s = sized(200, 900);
    try {
      const l = mount(LandscapeView, land(), { ...defaultAtlasUrl("landscape"), zoom: "near" });
      expect(l.container.querySelector(".ah-minimap")).not.toBeNull();
      l.unmount();
      const h = mount(HooksView, hooksSet(), { ...defaultAtlasUrl("hooks"), zoom: "near" });
      expect(h.container.querySelector(".ah-minimap")).toBeNull();
    } finally {
      s.restore();
    }
  });

  it("a linked node the level would stack is drawn selected in its group at any level; zooming out stays where it is put", () => {
    const url: AtlasUrl = { ...defaultAtlasUrl("landscape"), zoom: "middle", node: "skill:s9" };
    const plain = mount(LandscapeView, land(), { ...url, node: null });
    expect(plain.nodes().some((n) => n.dataset.node === "skill:s9")).toBe(false);
    plain.unmount();

    const m = mount(LandscapeView, land(), url);
    expect(m.node("skill:s9").getAttribute("aria-pressed")).toBe("true");
    expect(m.onUrl).not.toHaveBeenCalled();
    countsAgree(m);
    m.setUrl({ ...url, zoom: "far" });
    expect(m.onUrl).not.toHaveBeenCalled();
    expect(m.node("skill:s9").getAttribute("aria-pressed")).toBe("true");
    expect(m.nodes().filter((n) => n.dataset.node!.startsWith("skill:"))).toHaveLength(3);
    expect(m.toolbar().container.querySelector("[data-atlas-cap]")!.textContent).toMatch(/ of s9$/);
    countsAgree(m);
  });

  it("a selected node out of sight is scrolled into it by the shortest way, once; one in sight never moves", () => {
    expect([nearest(0, 200, 150, 100), nearest(100, 200, 50, 40), nearest(0, 200, 20, 50), nearest(30, 200, 30, 200), nearest(10, 200, 40, 500)]).toEqual([50, 50, 0, 30, 40]);
    const url = { ...defaultAtlasUrl("landscape"), zoom: "near" as const };
    const small = sized(200, 150);
    try {
      const m = mount(LandscapeView, land(), url);
      const far = m.nodes().reduce((a, b) => (px(b.style.top) + px(b.style.left) > px(a.style.top) + px(a.style.left) ? b : a));
      small.scrollTo.mockClear();
      m.setUrl({ ...url, node: far.dataset.node! });
      expect(small.scrollTo).toHaveBeenCalledTimes(1);
      expect(small.scrollTo).toHaveBeenCalledWith({ left: nearest(0, 200, px(far.style.left), px(far.style.width)), top: nearest(0, 150, px(far.style.top), px(far.style.height)) });
      m.setUrl({ ...url, node: far.dataset.node!, hideEdges: ["references"] });
      expect(small.scrollTo).toHaveBeenCalledTimes(1);
    } finally {
      small.restore();
    }
    const big = sized(20000, 20000);
    try {
      mount(LandscapeView, land(), { ...url, node: "skill:brew" });
      expect(big.scrollTo).not.toHaveBeenCalled();
    } finally {
      big.restore();
    }
  });

  it("every map reports the canvas's real size (onViewport)", () => {
    const s = sized(800, 600);
    try {
      for (const [View, set, view] of [
        [LandscapeView, land(), "landscape"],
        [DecisionsView, decisionsSet(), "decisions"],
        [HooksView, hooksSet(), "hooks"],
      ] as const) {
        const m = mount(View, set, defaultAtlasUrl(view));
        expect(m.props.onViewport, view).toHaveBeenCalledWith({ width: 800, height: 600 });
        m.unmount();
      }
    } finally {
      s.restore();
    }
  });

  it("F fits; Ctrl+F, Meta+F and Alt+F stay the browser's", () => {
    for (const [View, set, view] of [
      [LandscapeView, land(), "landscape"],
      [DecisionsView, decisionsSet(), "decisions"],
      [HooksView, hooksSet(), "hooks"],
    ] as const) {
      const m = mount(View, set, defaultAtlasUrl(view));
      const on = m.nodes()[0]!;
      expect(fireEvent.keyDown(on, { key: "f", ctrlKey: true }), view).toBe(true);
      expect(fireEvent.keyDown(on, { key: "f", metaKey: true }), view).toBe(true);
      expect(fireEvent.keyDown(on, { key: "F", altKey: true }), view).toBe(true);
      expect(fireEvent.keyDown(on, { key: "f" }), view).toBe(false);
      // The physical F key on a Cyrillic layout fits too; with Ctrl it stays the browser's.
      expect(fireEvent.keyDown(on, { key: "а", code: "KeyF" }), view).toBe(false);
      expect(fireEvent.keyDown(on, { key: "а", code: "KeyF", ctrlKey: true }), view).toBe(true);
      m.unmount();
    }
  });

  it("a stack is selectable in every view that has one - the inspector says what it holds; Enter and 'Zoom in' step the level in", () => {
    const hook = (i: number) => rawNode(`hook:PreToolUse:h${String(i).padStart(2, "0")}`, { label: `h${i}` });
    const cases = [
      [LandscapeView, land(), "landscape"],
      [DecisionsView, decisionsSet(), "decisions"],
      [
        HooksView,
        setOf(
          "hooks",
          Array.from({ length: 12 }, (_, i) => hook(i)),
        ),
        "hooks",
      ],
      [
        DeploymentView,
        setOf(
          "deployment",
          Array.from({ length: 20 }, (_, i) => rawNode(`directory:C:/d${String(i).padStart(2, "0")}`)),
        ),
        "deployment",
      ],
    ] as const;
    for (const [View, set, view] of cases) {
      const url = { ...defaultAtlasUrl(view), zoom: "far" as const };
      const m = mount(View, set, url);
      const stack = () => m.nodes().find((n) => n.dataset.count !== undefined)!;
      const id = stack().dataset.node!;
      const count = Number(stack().dataset.count);
      expect(count, view).toBeGreaterThan(0);
      expect(stack().textContent, view).toContain(`+${count} more`);
      expect(m.got.inspector, view).toBeNull();

      fireEvent.click(stack());
      expect(m.onUrl.mock.calls.at(-1)![0], view).toEqual({ ...url, node: id });
      const before = places(m);
      m.setUrl({ ...url, node: id });
      expect(stack().getAttribute("aria-pressed"), view).toBe("true");
      expect(places(m), view).toEqual(before);
      countsAgree(m);
      const panel = m.inspector().container.querySelector("[data-stack-panel]")!;
      expect(panel.querySelector("h4")!.textContent, view).toMatch(new RegExp(`^\\+${count} more in .+`));
      const members = [...panel.querySelectorAll<HTMLElement>("[data-stack-member]")];
      expect(members, view).toHaveLength(Math.min(count, 12));
      fireEvent.click(members[0]!);
      expect(m.onUrl.mock.calls.at(-1)![0], view).toEqual({ ...url, node: members[0]!.dataset.stackMember });
      fireEvent.click(panel.querySelector("[data-stack-zoom]")!);
      expect(m.onUrl.mock.calls.at(-1)![0], view).toEqual({ ...url, zoom: "middle", node: null });
      m.onUrl.mockClear();
      fireEvent.keyDown(stack(), { key: "Enter" });
      expect(m.onUrl.mock.calls.at(-1)![0], view).toEqual({ ...url, zoom: "middle", node: null });
      m.unmount();
    }
  });

  it("Ctrl + wheel moves one level per notch of 50, not per event; a pause forgets an unfinished turn; a plain wheel scrolls", () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    const url = { ...defaultAtlasUrl("landscape"), zoom: "far" as const };
    const m = mount(LandscapeView, land(), url);
    const stage = m.container.querySelector("[data-atlas-stage]")!;
    const wheel = (deltaY: number, ctrlKey: boolean) => {
      const e = new WheelEvent("wheel", { deltaY, ctrlKey, bubbles: true, cancelable: true });
      stage.dispatchEvent(e);
      return e.defaultPrevented;
    };
    expect(wheel(-120, false)).toBe(false);
    expect(m.onUrl).not.toHaveBeenCalled();
    expect(wheel(-30, true)).toBe(true);
    expect(m.onUrl).not.toHaveBeenCalled();
    wheel(-30, true);
    expect(m.onUrl).toHaveBeenCalledTimes(1);
    expect(m.onUrl).toHaveBeenLastCalledWith({ ...url, zoom: "middle" });
    wheel(-30, true);
    wheel(30, true);
    expect(m.onUrl).toHaveBeenCalledTimes(1);
    wheel(-30, true);
    vi.advanceTimersByTime(300);
    wheel(-30, true);
    expect(m.onUrl).toHaveBeenCalledTimes(1);
    wheel(-30, true);
    expect(m.onUrl).toHaveBeenCalledTimes(2);
  });

  it("a fast wheel moves one level in 250 ms at most", () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    const url = { ...defaultAtlasUrl("landscape"), zoom: "far" as const };
    const m = mount(LandscapeView, land(), url);
    const stage = m.container.querySelector("[data-atlas-stage]")!;
    const notch = () => stage.dispatchEvent(new WheelEvent("wheel", { deltaY: -100, ctrlKey: true, bubbles: true, cancelable: true }));
    notch();
    notch();
    vi.advanceTimersByTime(100);
    notch();
    expect(m.onUrl).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(260);
    notch();
    expect(m.onUrl).toHaveBeenCalledTimes(2);
  });

  it("the canvas's keys act anywhere but in a text field, a menu, a dialog or a popover; Enter stays a focused control's", () => {
    const box = document.createElement("div");
    box.innerHTML = '<input id="k-i"><div role="menu"><span id="k-m"></span></div><div role="dialog"><p id="k-d"></p></div><div popover=""><p id="k-o"></p></div><button id="k-b"></button><p id="k-p"></p>';
    document.body.append(box);
    const at = (id: string) => document.getElementById(`k-${id}`);
    expect(["i", "m", "d", "o", "b", "p"].map((id) => atlasKeyHere(at(id), "f"))).toEqual([false, false, false, false, true, true]);
    expect(["b", "p"].map((id) => atlasKeyHere(at(id), "Enter"))).toEqual([false, true]);
    expect(atlasKeyHere(null, "f")).toBe(true);
    box.remove();
  });

  it("a flag is said in the tooltip and the accessible name", () => {
    const m = mount(LandscapeView, land(), { ...defaultAtlasUrl("landscape"), zoom: "far" });
    const changedNode = m.nodes().find((n) => n.classList.contains("ah-node--warning") && n.dataset.count === undefined)!;
    expect(changedNode.title).toMatch(/check: \S+ changed \d\d\.\d\d\.\d{4} \d\d:\d\d/);
    expect(changedNode.getAttribute("aria-label")).toContain(t("atlasMaps.flag.changed"));
    m.unmount();
    const d = mount(DecisionsView, decisionsSet(), { ...defaultAtlasUrl("decisions"), zoom: "near" });
    expect(d.node("decision:repo@D10").getAttribute("aria-label")).toContain(t("atlasMaps.legend.uncited"));
    expect(d.node("file:repo/docs/notes.md").title).toContain("cites the superseded ");
    expect(d.node("decision:repo@D1").getAttribute("aria-label")).not.toContain(t("atlasMaps.legend.uncited"));
  });

  it("a source-changed node gets the amber frame and the time icon on the decisions map and the hook pipeline", () => {
    const base = decisionsSet();
    const dset = { ...base, nodes: base.nodes.map((n) => (n.ref === "decision:repo@D1" ? { ...n, sourceChanged: changed } : n)) };
    const d = mount(DecisionsView, dset, { ...defaultAtlasUrl("decisions"), zoom: "near" });
    const d1 = d.node("decision:repo@D1");
    expect(d1.classList.contains("ah-node--warning")).toBe(true);
    expect(d1.querySelector(`[aria-label="${t("atlasMaps.legend.changed")}"]`)).not.toBeNull();
    expect(d.node("decision:repo@D5").classList.contains("ah-node--warning")).toBe(false);
    d.unmount();

    const hbase = hooksSet();
    const hset = { ...hbase, nodes: hbase.nodes.map((n) => (n.ref === "hook:Stop:lint" ? { ...n, sourceChanged: changed } : n)) };
    const h = mount(HooksView, hset, { ...defaultAtlasUrl("hooks"), zoom: "near" });
    const lint = h.node("hook:Stop:lint");
    expect(lint.classList.contains("ah-node--warning")).toBe(true);
    expect(lint.querySelector(`[aria-label="${t("atlasMaps.legend.changed")}"]`)).not.toBeNull();
    expect(h.node("hook:PreToolUse:kettle").classList.contains("ah-node--warning")).toBe(false);
  });

  it("the hook pipeline's cap line - no line drawn; a selected hook says the hooks that share a rule with it, as the frame", () => {
    const url = { ...defaultAtlasUrl("hooks"), zoom: "near" as const };
    const m = mount(HooksView, hooksSet(), url);
    const bar = m.toolbar();
    expect(bar.container.querySelector("[data-atlas-cap]")!.textContent).toBe("7 edges, drawn for the selected node");
    bar.unmount();
    m.setUrl({ ...url, node: "hook:PreToolUse:git-guard" });
    const related = relatedHooks(hooksSet(), "hook:PreToolUse:git-guard").size - 1;
    expect(m.toolbar().container.querySelector("[data-atlas-cap]")!.textContent).toBe(related === 1 ? "showing 1 hook that shares a rule with git-guard" : `showing ${related} hooks that share a rule with git-guard`);
    expect(m.container.querySelectorAll(".ah-diagram__edges path")).toHaveLength(0);
  });

  it("over the cap of 40 lines the line says 'showing 40 of 78 edges'; a kind outside the thirteen groups and its edges are left off", () => {
    // One node per group and one of none, an edge between every two: 91 in the set, 78 between frames, 40 drawn.
    const kinds = [...landscapeBands.flat(), "weird"];
    const nodes = kinds.map((k) => rawNode(`${k}:one`));
    const edges = kinds.flatMap((a, i) => kinds.slice(i + 1).map((b) => rawEdge(`${a}-${b}`, `${a}:one`, "references", `${b}:one`)));
    expect(edges).toHaveLength(91);
    const m = mount(LandscapeView, setOf("landscape", nodes, edges), { ...defaultAtlasUrl("landscape"), zoom: "near" });
    const cap = m.toolbar().container.querySelector<HTMLElement>("[data-atlas-cap]")!;
    expect(cap.textContent).toBe("showing 40 of 78 edges");
    expect(m.nodes().some((n) => (n.dataset.node ?? "").startsWith("weird:"))).toBe(false);
    expect(cap.title).not.toBe("");
    countsAgree(m);
  });
});

// @vitest-environment jsdom
import { act, fireEvent, render } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState, type ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { en } from "@agentshub/core/i18n/en";
import { t } from "@agentshub/core/i18n/t";
import { graphFooterKeys } from "@agentshub/core/graph/footer";
import { edgeTypeKey, edgeTypes, nodeTypeKey, nodeTypes } from "@agentshub/core/graph/vocab";
import { formatGraphUrl, parseGraphUrl, type GraphUrl } from "@agentshub/core/graph/url";
import { walkF, we, wn } from "@agentshub/core/graph/testing/walks";
import type { WalkData } from "@agentshub/core/graph/view";
import { location$, navigate } from "../routes";
import { changeBus } from "../shell/changeBus";
import { deferred, fakeHub } from "../tasks/fakeHub";
import { GraphExplorer } from "./GraphExplorer";
import { GraphScreen, pileOf } from "./GraphScreen";
import { walkChanges } from "./useGraphWalk";

vi.mock("../ui/diagram/measure", () => ({
  createPlateMeasurer: () => Promise.resolve((text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0)),
}));

const plate = (text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0);

/** 140 docs and 20 cards beside the focus: 161 nodes, so the view piles. */
function piledWalk(): WalkData {
  const others = [...Array.from({ length: 140 }, (_, i) => wn(`file:d${String(i + 1).padStart(3, "0")}`)), ...Array.from({ length: 20 }, (_, i) => wn(`card:c${String(i + 1).padStart(2, "0")}`))];
  return {
    focus: "task:F",
    mode: "neighbourhood",
    depth: 1,
    nodes: [wn("task:F"), ...others],
    edges: others.map((n, i) => we(String(i + 1), "task:F", n.ref, "links-to")),
    rules: [{ kind: "links-to", direction: "BOTH" }],
    nodesCapped: false,
    edgesTotal: others.length,
    edgesCapped: false,
  };
}

interface Opts {
  walkFor?: (u: GraphUrl) => WalkData;
  measure?: ((text: string, icon: boolean) => number) | null;
  changed?: number;
  viewport?: { width: number; height: number };
}

function setup(start: string, o: Opts = {}) {
  const calls: { url: string; push: boolean }[] = [];
  const onRefresh = vi.fn();
  const walkFor = o.walkFor ?? ((u: GraphUrl) => ({ ...walkF(u.depth), focus: u.focus ?? "task:F" }));
  function Harness({ measure }: { measure: Opts["measure"] }) {
    const [url, setUrl] = useState(() => parseGraphUrl(start));
    return (
      <GraphExplorer
        url={url}
        walk={walkFor(url)}
        loading={false}
        error={null}
        measure={measure ?? null}
        viewport={o.viewport ?? { width: 1600, height: 900 }}
        onUrl={(next, push) => {
          calls.push({ url: formatGraphUrl(next), push: !!push });
          setUrl(parseGraphUrl(formatGraphUrl(next)));
        }}
        onRefresh={onRefresh}
        changed={o.changed ?? 0}
      />
    );
  }
  const utils = render(<Harness measure={o.measure === undefined ? plate : o.measure} />);
  const last = () => parseGraphUrl(calls[calls.length - 1]?.url ?? start);
  const el = (id: string) => utils.container.querySelector<HTMLElement>(`.ah-diagram [data-node="${CSS.escape(id)}"]`);
  return { ...utils, Harness, calls, last, el, onRefresh };
}

function picture(root: HTMLElement) {
  const boxes = [...root.querySelectorAll<HTMLElement>(".ah-diagram [data-node]")].map((n) => `${n.dataset.node} ${n.getAttribute("style")}`);
  const lines = [...root.querySelectorAll("path[data-edge]")].map((p) => `${p.getAttribute("data-edge")} ${p.getAttribute("d")}`).sort();
  const footer = root.querySelector("[data-graph-footer]")?.textContent ?? null;
  return { boxes, lines, footer };
}

const top = (el: HTMLElement | null) => Number.parseInt(el?.style.top ?? "NaN", 10);

beforeEach(() => {
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});

describe("GraphExplorer", () => {
  it("every key graphFooter, nodeTypeKey and edgeTypeKey can return exists in the catalogue", () => {
    const keys = [...graphFooterKeys, ...nodeTypes.map(nodeTypeKey), ...edgeTypes.map(edgeTypeKey)];
    expect(keys.filter((k) => !Object.hasOwn(en, k))).toEqual([]);
    expect(keys).toHaveLength(12 + 17 + 7);
  });

  it("selection changes no count, no node box and no line", async () => {
    const s = setup("?focus=task:F&depth=2");
    const before = picture(s.container);
    expect(before.boxes.length).toBe(10);
    await userEvent.setup().click(s.el("card:A")!);
    expect(s.last().selected).toBe("card:A");
    expect(s.el("card:A")!.getAttribute("aria-pressed")).toBe("true");
    expect(picture(s.container)).toEqual(before);
  });

  it("the picture does not move when measure arrives", () => {
    const s = setup("?focus=task:F&depth=2", { measure: null });
    const before = picture(s.container);
    expect(s.container.querySelectorAll("[data-label]")).toHaveLength(0);
    s.rerender(<s.Harness measure={plate} />);
    expect(picture(s.container)).toEqual(before);
    expect(s.container.querySelectorAll("[data-label]").length).toBeGreaterThan(0);
  });

  it("Enter on the selected node refocuses and pushes the URL", async () => {
    const s = setup("?focus=task:F&depth=2");
    const user = userEvent.setup();
    await user.click(s.el("card:A")!);
    expect(s.calls.at(-1)?.push).toBe(false);
    await user.keyboard("{Enter}");
    expect(s.calls.at(-1)).toEqual({ url: expect.stringContaining("focus=card%3AA") as unknown, push: true });
    expect(s.last().focus).toBe("card:A");
    expect(s.el("card:A")!.className).toContain("ah-node--current");
    expect(s.last().selected).toBe("card:A");
    expect(s.el("card:A")!.className).toContain("ah-node--selected");
    expect(s.container.querySelector(".ah-edge--selected")).toBeNull();
  });

  it("a link with no sel draws the focus selected (frame Graph), its lines in their tones; Esc on another node returns there", async () => {
    const s = setup("?focus=task:F&depth=2");
    expect(s.el("task:F")!.className).toContain("ah-node--selected");
    expect(s.container.querySelector(".ah-edge--selected")).toBeNull();
    const user = userEvent.setup();
    await user.click(s.el("card:A")!);
    expect(s.el("task:F")!.className).not.toContain("ah-node--selected");
    await user.keyboard("{Escape}");
    expect(s.last().selected).toBeNull();
    expect(s.el("task:F")!.className).toContain("ah-node--selected");
  });

  it('Enter on a pile opens a group of 12 and "+N more"', async () => {
    const s = setup("?focus=task:F", { walkFor: () => piledWalk() });
    const pile = s.el("pile:1:doc")!;
    expect(pile.dataset.count).toBe("140");
    pile.focus();
    await userEvent.setup().keyboard("{Enter}");
    expect(s.last().open).toEqual({ "pile:1:doc": 12 });
    expect(s.container.querySelector('[data-group="pile:1:doc"]')).not.toBeNull();
    expect(s.container.querySelectorAll('.ah-diagram [data-node^="file:"]')).toHaveLength(12);
    expect(s.el("more:1:doc")!.dataset.count).toBe("128");
    expect(s.el("more:1:doc")!.textContent).toContain("+128 more");
  });

  it('Enter on "+N more" adds the next 12 and no node above it moves', async () => {
    const s = setup("?focus=task:F&open=pile:1:doc:12", { walkFor: () => piledWalk() });
    const more = s.el("more:1:doc")!;
    const moreTop = top(more);
    const above = [...s.container.querySelectorAll<HTMLElement>(".ah-diagram [data-node]")].filter((n) => top(n) < moreTop).map((n) => [n.dataset.node!, top(n)] as const);
    expect(above.length).toBeGreaterThanOrEqual(13);
    more.focus();
    await userEvent.setup().keyboard("{Enter}");
    expect(s.last().open).toEqual({ "pile:1:doc": 24 });
    expect(s.container.querySelectorAll('.ah-diagram [data-node^="file:"]')).toHaveLength(24);
    for (const [id, y] of above) expect(top(s.el(id)), id).toBe(y);
    expect(s.el("more:1:doc")!.dataset.count).toBe("116");
  });

  it("a click or Enter on the focus (selected from the start) keeps the opened piles and pushes nothing", async () => {
    const s = setup("?focus=task:F&open=pile:1:doc:12", { walkFor: () => piledWalk() });
    const user = userEvent.setup();
    expect(s.el("task:F")!.className).toContain("ah-node--selected");
    await user.click(s.el("task:F")!);
    s.el("task:F")!.focus();
    await user.keyboard("{Enter}");
    expect(s.calls).toEqual([]);
    expect(s.container.querySelectorAll('.ah-diagram [data-node^="file:"]')).toHaveLength(12);
  });

  it("with the focus selected an opened pile in the second ring keeps its frame lit, as its members", async () => {
    const hub = wn("card:H");
    const docs = Array.from({ length: 140 }, (_, i) => wn(`file:d${String(i + 1).padStart(3, "0")}`));
    const cards = Array.from({ length: 20 }, (_, i) => wn(`card:c${String(i + 1).padStart(2, "0")}`));
    const walk: WalkData = {
      focus: "task:F",
      mode: "neighbourhood",
      depth: 2,
      nodes: [wn("task:F"), hub, ...cards, ...docs],
      edges: [we("h", "task:F", hub.ref, "links-to"), ...cards.map((n, i) => we(`c${i}`, "task:F", n.ref, "links-to")), ...docs.map((n, i) => we(String(i + 1), hub.ref, n.ref, "links-to"))],
      rules: [{ kind: "links-to", direction: "BOTH" }],
      nodesCapped: false,
      edgesTotal: docs.length + cards.length + 1,
      edgesCapped: false,
    };
    const s = setup("?focus=task:F&depth=2", { walkFor: () => walk });
    s.el("pile:2:doc")!.focus();
    await userEvent.setup().keyboard("{Enter}");
    const group = s.container.querySelector<HTMLElement>('.ah-diagram [data-group="pile:2:doc"]')!;
    expect(s.last().selected).toBeNull();
    expect(s.el("task:F")!.className).toContain("ah-node--selected");
    expect(s.el("file:d001")!.className).not.toContain("ah-node--dimmed");
    expect(group.className).not.toContain("ah-group--dimmed");
  });

  it('Ctrl + wheel down goes to Middle, the footer says "middle"', () => {
    const s = setup("?focus=task:F&depth=2");
    const canvas = s.container.querySelector<HTMLElement>("[data-graph-canvas]")!;
    expect(fireEvent.wheel(canvas, { deltaY: 100 })).toBe(true);
    expect(s.calls).toEqual([]);
    expect(fireEvent.wheel(canvas, { deltaY: 100, ctrlKey: true })).toBe(false);
    expect(s.last().level).toBe("middle");
    expect(s.container.querySelector('[data-footer="graph.footer.level.middle"]')?.textContent).toBe("middle");
    expect(s.container.querySelector('.ah-zoom [role="status"]')?.textContent).toBe("Middle");
    fireEvent.wheel(canvas, { deltaY: -100, ctrlKey: true });
    expect(s.last().level).toBe("near");
  });

  it("R refreshes", () => {
    const s = setup("?focus=task:F");
    fireEvent.keyDown(document.body, { key: "r" });
    expect(s.onRefresh).toHaveBeenCalledTimes(1);
    fireEvent.keyDown(document.body, { key: "R", shiftKey: true });
    expect(s.onRefresh).toHaveBeenCalledTimes(2);
    fireEvent.keyDown(document.body, { key: "r", ctrlKey: true });
    expect(s.onRefresh).toHaveBeenCalledTimes(2);
    // By the physical key on a Cyrillic layout; with Ctrl it stays the browser's.
    fireEvent.keyDown(document.body, { key: "к", code: "KeyR" });
    expect(s.onRefresh).toHaveBeenCalledTimes(3);
    fireEvent.keyDown(document.body, { key: "к", code: "KeyR", ctrlKey: true });
    expect(s.onRefresh).toHaveBeenCalledTimes(3);
  });

  it('edgesCapped shows "first 4,000 of N edges"', () => {
    const s = setup("?focus=task:F&depth=2", { walkFor: (u) => ({ ...walkF(u.depth), edgesCapped: true, edgesTotal: 5210, nodesCapped: true }) });
    expect(s.container.querySelector('[data-footer="graph.footer.edgesCapped"]')?.textContent).toBe("first 4,000 of 5,210 edges");
    expect(s.container.querySelector('[data-footer="graph.footer.walkCapped"]')?.textContent).toBe("first 1,000 nodes");
  });

  it("no horizontal page scroll at 720 px", () => {
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 720 });
    const s = setup("?focus=task:F", { walkFor: () => piledWalk(), viewport: { width: 400, height: 600 } });
    expect(s.container.querySelector('[aria-label="Search and filters"] [aria-expanded]')?.getAttribute("aria-expanded")).toBe("false");
    const canvas = s.container.querySelector<HTMLElement>("[data-graph-canvas]")!;
    expect(canvas.contains(s.container.querySelector(".ah-diagram"))).toBe(true);
    const outside = [...s.container.querySelectorAll<HTMLElement>("[style]")].filter((n) => !canvas.contains(n) && Number.parseInt(n.style.width, 10) > 720);
    expect(outside.map((n) => n.className)).toEqual([]);
    expect(s.container.scrollWidth).toBeLessThanOrEqual(720);
  });

  it("the collapsed left column is capped at its stored width, so an open island in it never widens it", () => {
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1440 });
    const s = setup("?focus=task:F", { walkFor: () => piledWalk() });
    const left = s.container.querySelector<HTMLElement>('[data-side="left"]')!;
    expect(s.container.querySelector('[aria-label="Search and filters"] [aria-expanded]')?.getAttribute("aria-expanded")).toBe("false");
    expect(left.style.maxWidth).toMatch(/^\d+px$/);
  });
});

/** Every GraphNode is a Relay node: an id per ref. */
function answer(w: WalkData) {
  const node = (n: WalkData["nodes"][number]) => ({ id: `gn:${n.ref}`, ...n, fact: n.fact ?? null, task: n.task ?? null });
  return {
    data: {
      graphWalk: {
        focus: node(w.nodes.find((n) => n.ref === w.focus)!),
        nodes: w.nodes.map(node),
        edges: w.edges,
        rules: w.rules,
        nodesCapped: w.nodesCapped,
        edgesTotal: w.edgesTotal,
        edgesCapped: w.edgesCapped,
        readAt: "2026-10-10T10:00:00Z",
      },
    },
  };
}
/** Testing Library's `waitFor` polls with the faked clock, which lets the fake hub answer. */
async function drawn(root: HTMLElement) {
  for (let i = 0; i < 50 && !root.querySelector(".ah-diagram"); i++) await act(() => vi.advanceTimersByTimeAsync(10));
  expect(root.querySelector(".ah-diagram")).not.toBeNull();
}
const waitingAnswer = { data: { waitingForMe: { totalCount: 0, pageInfo: { hasNextPage: false, endCursor: null }, edges: [] } } };
const graphEvent = (seq: number, entity = "graph-edge") => ({ seq, truncated: false, entity, entityId: seq, op: "update", at: "2026-10-10T10:00:00Z", agent: null, session: null });

describe("GraphScreen live changes", () => {
  afterEach(() => {
    vi.useRealTimers();
    navigate("/", true);
  });

  function screenWith(answers: (call: number) => WalkData, o: { raw?: (call: number) => unknown; at?: string } = {}) {
    let n = 0;
    const hub = fakeHub({ useGraphWalkQuery: () => (o.raw ? o.raw(n++) : answer(answers(n++))), WaitingIslandQuery: () => waitingAnswer });
    navigate(o.at ?? "/graph?focus=task:F&depth=2", true);
    const frame = (s: { left?: ReactNode; main: ReactNode; right?: ReactNode }) => (
      <div>
        {s.left}
        {s.main}
        {s.right}
      </div>
    );
    const utils = render(
      <hub.wrapper>
        <GraphScreen place={{ id: "graph", path: "/graph", label: "nav.graph", icon: "branches" }}>{frame}</GraphScreen>
      </hub.wrapper>,
    );
    return { ...utils, hub };
  }

  it("a change the scope does not see raises no pill", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const s = screenWith(() => walkF(2));
    await drawn(s.container);
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(1);
    // A burst of events: one background refetch after it.
    for (let i = 1; i <= 5; i++) {
      act(() => changeBus.emit(graphEvent(i, i % 2 ? "graph-edge" : "graph-node")));
      await act(() => vi.advanceTimersByTimeAsync(200));
    }
    act(() => changeBus.emit({ ...graphEvent(6), entity: "task" }));
    await act(() => vi.advanceTimersByTimeAsync(1_100));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
    expect(s.hub.named("useGraphWalkQuery")[1]!.variables).toEqual(s.hub.named("useGraphWalkQuery")[0]!.variables);
    expect(s.container.querySelector("[data-graph-changed]")).toBeNull();
    expect(s.container.textContent).not.toContain("Graph changed");
  });

  it("a visible change raises the pill with its count and changes nothing else", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const more = (): WalkData => {
      const w = walkF(2);
      return { ...w, edges: [...w.edges, we("20", "card:A", "fact:G", "names"), we("21", "fact:B", "fact:C", "relates")], edgesTotal: 14 };
    };
    const s = screenWith((call) => (call === 0 ? walkF(2) : more()));
    await drawn(s.container);
    const before = picture(s.container);
    act(() => changeBus.emit(graphEvent(1)));
    await act(() => vi.advanceTimersByTimeAsync(1_100));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
    const pill = s.container.querySelector<HTMLElement>("[data-graph-changed]");
    expect(pill?.textContent).toBe(t("graphFrame.changed", { count: 2 }));
    expect(picture(s.container)).toEqual(before);
    // Once the pill shows, refetches are at least 10 s apart.
    act(() => changeBus.emit(graphEvent(2)));
    await act(() => vi.advanceTimersByTimeAsync(2_000));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
    await act(() => vi.advanceTimersByTimeAsync(8_000));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(3);
    expect(picture(s.container)).toEqual(before);
    fireEvent.click(pill!);
    expect(s.container.querySelector("[data-graph-changed]")).toBeNull();
    expect(picture(s.container).footer).not.toEqual(before.footer);
    expect(parseGraphUrl(location$.get().split("?")[1] ?? "").focus).toBe("task:F");
  });

  const notFoundAnswer = (message: string) => ({ data: null, errors: [{ message, path: ["graphWalk"], extensions: { code: "NOT_FOUND" } }] });

  it("an unknown project is an error banner naming it, not a node missing from the graph", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const s = screenWith(() => walkF(2), { raw: () => notFoundAnswer("project GONE does not exist"), at: "/graph?focus=task:F&project=GONE" });
    for (let i = 0; i < 20 && !s.container.querySelector(".ah-banner"); i++) await act(() => vi.advanceTimersByTimeAsync(10));
    expect(s.container.querySelector(".ah-banner")?.textContent).toContain("project GONE does not exist");
    expect(s.container.textContent).not.toContain("is not in the graph");
  });

  it("an unknown focus node is the not-found state", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const s = screenWith(() => walkF(2), { raw: () => notFoundAnswer("node task:F does not exist") });
    for (let i = 0; i < 20 && !s.container.textContent?.includes("is not in the graph"); i++) await act(() => vi.advanceTimersByTimeAsync(10));
    expect(s.container.textContent).toContain(t("graphFrame.notFound", { ref: "task:F" }));
    expect(s.container.querySelector(".ah-banner")).toBeNull();
  });

  it("one request in flight: events while a refetch is out wait for its answer, then go in one more", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const late = deferred<unknown>();
    const s = screenWith(() => walkF(2), { raw: (call) => (call === 1 ? late.promise : answer(walkF(2))) });
    await drawn(s.container);
    act(() => changeBus.emit(graphEvent(1)));
    await act(() => vi.advanceTimersByTimeAsync(1_100));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
    for (let i = 2; i < 6; i++) {
      act(() => changeBus.emit(graphEvent(i)));
      await act(() => vi.advanceTimersByTimeAsync(5_000));
    }
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
    await act(async () => {
      late.resolve(answer(walkF(2)));
      await vi.advanceTimersByTimeAsync(10);
    });
    await act(() => vi.advanceTimersByTimeAsync(1_100));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(3);
  });

  it("a change during the first read is refetched once the walk is drawn", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const first = deferred<unknown>();
    const s = screenWith(() => walkF(2), { raw: (call) => (call === 0 ? first.promise : answer(walkF(2))) });
    await act(() => vi.advanceTimersByTimeAsync(10));
    act(() => changeBus.emit(graphEvent(1)));
    await act(async () => {
      first.resolve(answer(walkF(2)));
      await vi.advanceTimersByTimeAsync(10);
    });
    await drawn(s.container);
    await act(() => vi.advanceTimersByTimeAsync(1_100));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
  });

  it("R during the first read sends no second request; R with no pill reads again and draws it", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const first = deferred<unknown>();
    const changed = (): WalkData => ({ ...walkF(2), edges: [...walkF(2).edges, we("21", "fact:B", "fact:C", "relates")], edgesTotal: 13 });
    const s = screenWith(() => walkF(2), { raw: (call) => (call === 0 ? first.promise : answer(changed())) });
    await act(() => vi.advanceTimersByTimeAsync(10));
    fireEvent.keyDown(document.body, { key: "r" });
    await act(() => vi.advanceTimersByTimeAsync(100));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(1);
    await act(async () => {
      first.resolve(answer(walkF(2)));
      await vi.advanceTimersByTimeAsync(10);
    });
    await drawn(s.container);
    const before = picture(s.container);
    fireEvent.keyDown(document.body, { key: "r" });
    await act(() => vi.advanceTimersByTimeAsync(50));
    expect(s.hub.named("useGraphWalkQuery")).toHaveLength(2);
    expect(s.container.querySelector("[data-graph-changed]")).toBeNull();
    expect(picture(s.container).lines).not.toEqual(before.lines);
  });

  it("a focus reached by the browser's Back is not pushed onto the focus history", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    const s = screenWith(() => walkF(2), { raw: (call) => answer(call === 1 ? { ...walkF(2), focus: "card:A" } : walkF(2)) });
    await drawn(s.container);
    const node = s.container.querySelector<HTMLElement>('.ah-diagram [data-node="card:A"]')!;
    fireEvent.click(node);
    node.focus();
    fireEvent.keyDown(node, { key: "Enter" });
    expect(parseGraphUrl(location$.get().split("?")[1] ?? "").focus).toBe("card:A");
    act(() => {
      window.history.replaceState(null, "", "/graph?focus=task%3AF&depth=2");
      window.dispatchEvent(new PopStateEvent("popstate"));
    });
    await drawn(s.container);
    expect(parseGraphUrl(location$.get().split("?")[1] ?? "").focus).toBe("task:F");
    fireEvent.keyDown(document.body, { key: "Backspace" });
    expect(parseGraphUrl(location$.get().split("?")[1] ?? "").focus).toBe("task:F");
    expect(s.getByRole("button", { name: "Back to the previous focus" })).toHaveProperty("disabled", true);
  });
});

describe("walkChanges", () => {
  it("counts nodes and edges added, removed and relabelled, and a change of the caps", () => {
    const w = walkF(2);
    expect(walkChanges(w, walkF(2))).toBe(0);
    const removedNode = { ...w, nodes: w.nodes.filter((n) => n.ref !== "fact:U") };
    expect(walkChanges(w, removedNode)).toBe(1);
    const relabelled = { ...w, nodes: w.nodes.map((n) => (n.ref === "card:A" ? { ...n, label: "renamed" } : n)) };
    expect(walkChanges(w, relabelled)).toBe(1);
    const removedEdge = { ...w, edges: w.edges.filter((e) => e.id !== "1"), edgesTotal: w.edgesTotal - 1 };
    expect(walkChanges(w, removedEdge)).toBe(1);
    // A total the returned edges do not explain is one more difference.
    expect(walkChanges(w, { ...removedEdge, edgesTotal: w.edgesTotal })).toBe(2);
    const rewired = { ...w, edges: w.edges.map((e) => (e.id === "2" ? { ...e, kind: "names" } : e)) };
    expect(walkChanges(w, rewired)).toBe(1);
    const capped = { ...w, edgesCapped: true, edgesTotal: 5000 };
    const more = { ...capped, edgesTotal: 5100 };
    expect(walkChanges(capped, more)).toBe(1);
    expect(walkChanges(w, { ...w, nodesCapped: true })).toBe(1);
  });
});

describe("pileOf: the inspector's pile", () => {
  const vp = { width: 1600, height: 900 };
  it("a selected pile: its type, count and first members", () => {
    const info = pileOf(piledWalk(), parseGraphUrl("?focus=task:F&sel=pile:1:doc"), vp);
    expect(info && { type: info.type, count: info.count, members: info.members.length }).toEqual({ type: "doc", count: 140, members: 12 });
  });
  it("an opened pile stays selected and is read from its group", () => {
    const info = pileOf(piledWalk(), parseGraphUrl("?focus=task:F&sel=pile:1:doc&open=pile:1:doc:12"), vp);
    expect(info && { type: info.type, count: info.count, members: info.members.length }).toEqual({ type: "doc", count: 140, members: 12 });
  });
  it("at depth 2 the pile of the drawn picture is found", () => {
    const w = piledWalk();
    const deeper: WalkData = { ...w, depth: 2, nodes: [...w.nodes, wn("card:far")], edges: [...w.edges, we("x", "card:c01", "card:far", "links-to")], edgesTotal: w.edgesTotal + 1 };
    const info = pileOf(deeper, parseGraphUrl("?focus=task:F&depth=2&sel=pile:1:doc"), vp);
    expect(info?.count).toBe(140);
  });
});

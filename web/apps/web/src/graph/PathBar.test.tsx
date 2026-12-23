// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "@agentshub/core/i18n/t";
import { parseGraphUrl } from "@agentshub/core/graph/url";
import { we, wn } from "@agentshub/core/graph/testing/walks";
import type { PathsData } from "@agentshub/core/graph/paths";
import { defaultMetrics } from "@agentshub/core/layout/types";
import { location$, navigate } from "../routes";
import { changeBus } from "../shell/changeBus";
import { fakeHub } from "../tasks/fakeHub";
import { GraphScreen } from "./GraphScreen";

vi.mock("../ui/diagram/measure", () => ({
  createPlateMeasurer: () => Promise.resolve((text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0)),
}));

const A = wn("task:A", { task: { code: "A", title: "Alpha task", status: "open", project: "DEMO", colourSlot: 1 } });
const B = wn("task:B", { task: { code: "B", title: "Beta task", status: "open", project: "DEMO", colourSlot: 1 } });
const M1 = wn("card:M1");
const M2 = wn("file:M2");
const M3 = wn("card:M3");
const M4 = wn("skill:M4");

/** A to B three ways: through M1 (2 steps), M2 and M3 (3), M4 (2). M1-M2 and M2-M4 are on no path. */
function threePaths(): PathsData {
  return {
    from: A,
    to: B,
    paths: [
      { nodes: [A, M1, B], edges: [we("e1", "task:A", "card:M1", "links-to"), we("e2", "card:M1", "task:B", "links-to")] },
      {
        nodes: [A, M2, M3, B],
        edges: [we("e3", "task:A", "file:M2", "names"), we("e4", "file:M2", "card:M3", "links-to"), we("e5", "card:M3", "task:B", "links-to")],
      },
      { nodes: [A, M4, B], edges: [we("e6", "task:A", "skill:M4", "runs"), we("e7", "skill:M4", "task:B", "runs")] },
    ],
    others: [we("o1", "card:M1", "file:M2", "relates"), we("o2", "file:M2", "skill:M4", "relates")],
    maxSteps: 6,
  };
}
const twoPaths = (): PathsData => ({ ...threePaths(), paths: threePaths().paths.slice(0, 2), others: [] });
const noPath = (): PathsData => ({ ...threePaths(), paths: [], others: [] });

const gnode = (n: ReturnType<typeof wn>) => ({ id: `gn:${n.ref}`, ...n, fact: n.fact ?? null, task: n.task ?? null });
const pathsAnswer = (p: PathsData) => ({
  data: {
    graphPaths: {
      from: gnode(p.from),
      to: gnode(p.to),
      paths: p.paths.map((x) => ({ nodes: x.nodes.map(gnode), edges: x.edges })),
      others: p.others,
      maxSteps: p.maxSteps,
    },
  },
});
const searchAnswer = (refs: string[]) => ({ data: { graphSearch: { capped: false, nodes: refs.map((r) => gnode(wn(r))) } } });
const waitingAnswer = { data: { waitingForMe: { totalCount: 0, pageInfo: { hasNextPage: false, endCursor: null }, edges: [] } } };
const failure = (message: string, code: string) => ({ data: null, errors: [{ message, path: ["graphPaths"], extensions: { code } }] });

type Handler = (v: Record<string, unknown>) => unknown;
const frame = (s: { left?: ReactNode; main: ReactNode; right?: ReactNode }) => (
  <div>
    {s.left}
    {s.main}
    {s.right}
  </div>
);

function mount(at: string, paths: Handler, search: Handler = () => searchAnswer(["task:B"])) {
  const hub = fakeHub({ useGraphPathsQuery: paths, GraphSearchQuery: search, WaitingIslandQuery: () => waitingAnswer, GraphInspectorQuery: () => ({ data: { graphNode: null } }) });
  navigate(at, true);
  const utils = render(
    <hub.wrapper>
      <GraphScreen place={{ id: "graph", path: "/graph", label: "nav.graph", icon: "branches" }}>{frame}</GraphScreen>
    </hub.wrapper>,
  );
  const el = (id: string) => utils.container.querySelector<HTMLElement>(`.ah-diagram [data-node="${CSS.escape(id)}"]`);
  return { ...utils, hub, el };
}

/** Runs pending answers and timers within `ms` on fake time, then hands the clock back (userEvent needs real
 * timers). */
const settle = async (ms = 60) => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
};
const drawn = (root: HTMLElement) => waitFor(() => expect(root.querySelector(".ah-diagram")).not.toBeNull());
const urlNow = () => parseGraphUrl(location$.get().split("?")[1] ?? "");
const top = (el: HTMLElement | null) => Number.parseInt(el?.style.top ?? "NaN", 10);
/** A drawn line's id is its two ends, the first by column. */
const lineOf: Record<string, string> = {
  e1: "task:A|card:M1",
  e2: "card:M1|task:B",
  e3: "task:A|file:M2",
  e4: "file:M2|card:M3",
  e5: "card:M3|task:B",
  e6: "task:A|skill:M4",
  e7: "skill:M4|task:B",
};
const edge = (root: HTMLElement, id: string) => root.querySelector<SVGElement>(`path[data-edge="${CSS.escape(lineOf[id] ?? id)}"]`);
const radio = (n: number) => screen.getByRole<HTMLButtonElement>("radio", { name: String(n) });

const START = "/graph?focus=task:A&mode=p&to=task:B";

beforeEach(() => {
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  navigate("/", true);
});

describe("Path mode, names and panes", () => {
  it("before an end is chosen the From chip names the focus, never its raw ref", async () => {
    const card = "card:C:/Users/x/.claude/projects/p/memory/sample-card.md";
    const hub = fakeHub({
      useGraphPathsQuery: () => pathsAnswer(threePaths()),
      GraphSearchQuery: () => searchAnswer([]),
      WaitingIslandQuery: () => waitingAnswer,
      GraphInspectorQuery: (v) =>
        v.ref === card ? { data: { graphNode: { ...gnode(wn(card, { label: "sample-card" })), edges: { total: 0, byKind: [], pageInfo: { hasNextPage: false, endCursor: null }, edges: [] } } } } : { data: { graphNode: null } },
    });
    navigate(`/graph?focus=${encodeURIComponent(card)}&mode=p`, true);
    const { container } = render(
      <hub.wrapper>
        <GraphScreen place={{ id: "graph", path: "/graph", label: "nav.graph", icon: "branches" }}>{frame}</GraphScreen>
      </hub.wrapper>,
    );
    const chip = () => container.querySelector('[role="toolbar"]')?.textContent ?? "";
    await waitFor(() => expect(chip()).toContain("sample-card"));
    expect(chip()).not.toContain("C:/Users");
  });

  it("the steps pane carries the inspector's padding", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const steps = await waitFor(() => s.container.querySelector<HTMLElement>("[data-path-step]")!);
    expect(steps.closest(".ah-inspector")).not.toBeNull();
  });
});

describe("Path mode", () => {
  it("three paths: the ends and path 1 on one row, paths 2 and 3 two grid rows apart below", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const row0 = top(s.el("task:A"));
    expect(top(s.el("task:B"))).toBe(row0);
    expect(top(s.el("card:M1"))).toBe(row0);
    const two = defaultMetrics.rowPitch * 2;
    expect(top(s.el("file:M2"))).toBe(row0 + two);
    expect(top(s.el("card:M3"))).toBe(row0 + two);
    expect(top(s.el("skill:M4"))).toBe(row0 + two * 2);
    expect(s.hub.named("useGraphPathsQuery")).toHaveLength(1);
    expect(s.hub.named("useGraphPathsQuery")[0]!.variables).toEqual({ from: "task:A", to: "task:B", scope: null });
    expect(s.container.querySelector('[role="toolbar"]')?.textContent).toContain("Alpha task");
  });

  it('the node and edge filters are disabled with "Path shows every step"', async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const boxes = [...s.container.querySelectorAll<HTMLInputElement>('input[type="checkbox"][data-node-type], input[type="checkbox"][data-edge-type]')];
    expect(boxes).toHaveLength(17 + 7);
    expect(boxes.filter((b) => !b.disabled)).toEqual([]);
    expect(s.container.textContent).toContain("Path shows every step");
  });

  it("2 dims paths 1 and 3", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const dimmed = (id: string) => edge(s.container, id)!.getAttribute("class")!.includes("ah-edge--dimmed");
    expect([dimmed("e1"), dimmed("e3"), dimmed("e6")]).toEqual([false, true, true]);
    fireEvent.keyDown(document.body, { key: "2" });
    expect(urlNow().path).toBe(1);
    expect([dimmed("e1"), dimmed("e2"), dimmed("e3"), dimmed("e5"), dimmed("e6"), dimmed("e7")]).toEqual([true, true, false, false, true, true]);
    expect(radio(2).getAttribute("aria-checked")).toBe("true");
  });

  it("others appear in the footer as held back, not drawn", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    expect(s.container.querySelector("[data-graph-footer] .ah-graph__footer-line")?.textContent).toBe("6 nodes · 9 edges · 2 off the path");
    expect(s.container.querySelector('[data-footer="graph.footer.offPath"]')?.textContent).toBe("2 off the path");
    const drawnLines = [...s.container.querySelectorAll("path[data-edge]")].map((x) => x.getAttribute("data-edge"));
    expect(drawnLines.sort()).toEqual(Object.values(lineOf).sort());
  });

  it("a missing to asks for it and reads nothing", async () => {
    const s = mount("/graph?focus=task:A&mode=p", () => pathsAnswer(threePaths()));
    await settle();
    expect(s.container.textContent).toContain(t("graphPath.needTo"));
    expect(s.container.querySelector(".ah-diagram")).toBeNull();
    expect(s.hub.named("useGraphPathsQuery")).toHaveLength(0);
  });

  it('no path is the empty state "No connection within 6 steps", with every path choice disabled', async () => {
    const s = mount(START, () => pathsAnswer(noPath()));
    await settle();
    expect(s.container.textContent).toContain("No connection within 6 steps");
    expect([1, 2, 3].map((n) => radio(n).disabled)).toEqual([true, true, true]);
    expect(s.container.querySelector(".ah-banner")).toBeNull();
  });

  it("the URL carries to and path: to and the choice are replaced, a focus change is pushed and keeps both", async () => {
    const push = vi.spyOn(window.history, "pushState");
    const replace = vi.spyOn(window.history, "replaceState");
    const s = mount(
      "/graph?focus=task:A&mode=p",
      () => pathsAnswer(threePaths()),
      () => searchAnswer(["task:B"]),
    );
    await settle();
    const user = userEvent.setup({ delay: null });
    await user.click(screen.getByRole("button", { name: t("graphPath.toChoose") }));
    const dialog = screen.getByRole("dialog");
    await user.type(within(dialog).getByRole("searchbox"), "B");
    await user.click(await within(dialog).findByTitle("task:B"));
    await settle();
    expect(urlNow().to).toBe("task:B");
    expect(push).not.toHaveBeenCalled();
    expect(replace).toHaveBeenCalled();
    await drawn(s.container);
    await user.click(radio(3));
    expect(urlNow()).toMatchObject({ to: "task:B", path: 2, focus: "task:A", mode: "path" });
    expect(push).not.toHaveBeenCalled();
    const m1 = s.el("card:M1")!;
    await user.click(m1);
    m1.focus();
    await user.keyboard("{Enter}");
    expect(push).toHaveBeenCalledTimes(1);
    expect(urlNow()).toMatchObject({ focus: "card:M1", to: "task:B", path: 0, mode: "path" });
  });

  it("Back returns to the previous focus keeping the end, and pushes nothing onto the focus history", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const user = userEvent.setup({ delay: null });
    const m1 = s.el("card:M1")!;
    await user.click(m1);
    m1.focus();
    await user.keyboard("{Enter}");
    expect(urlNow().focus).toBe("card:M1");
    const back = screen.getByRole<HTMLButtonElement>("button", { name: t("graphFrame.back") });
    expect(back.disabled).toBe(false);
    await user.click(back);
    expect(urlNow()).toMatchObject({ focus: "task:A", to: "task:B", mode: "path" });
    expect(screen.getByRole<HTMLButtonElement>("button", { name: t("graphFrame.back") }).disabled).toBe(true);
  });

  it("keys 1-3 pick a path and are disabled past the paths found", async () => {
    const s = mount(START, () => pathsAnswer(twoPaths()));
    await drawn(s.container);
    expect([1, 2, 3].map((n) => radio(n).disabled)).toEqual([false, false, true]);
    fireEvent.keyDown(document.body, { key: "3" });
    expect(urlNow().path).toBe(0);
    fireEvent.keyDown(document.body, { key: "2" });
    expect(urlNow().path).toBe(1);
    fireEvent.keyDown(document.body, { key: "1" });
    expect(urlNow().path).toBe(0);
  });

  it("a path in the URL past the paths found draws the last one found, and the URL is corrected by a replace", async () => {
    const push = vi.spyOn(window.history, "pushState");
    const replace = vi.spyOn(window.history, "replaceState");
    const s = mount(`${START}&path=3`, () => pathsAnswer(twoPaths()));
    await drawn(s.container);
    await settle();
    expect(urlNow().path).toBe(1);
    expect(replace).toHaveBeenCalled();
    expect(push).not.toHaveBeenCalled();
    expect(radio(2).getAttribute("aria-checked")).toBe("true");
    expect(edge(s.container, "e3")!.getAttribute("class")).not.toContain("ah-edge--dimmed");
    expect(edge(s.container, "e1")!.getAttribute("class")).toContain("ah-edge--dimmed");
  });

  it("keys typed in the to box never reach the explorer, and a chord is never stopped", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const user = userEvent.setup({ delay: null });
    await user.click(screen.getByRole("button", { name: "Beta task" }));
    const box = within(screen.getByRole("dialog")).getByRole("searchbox");
    await user.type(box, "r2");
    await settle(250);
    expect((box as HTMLInputElement).value).toBe("r2");
    expect(urlNow().path).toBe(0);
    expect(s.hub.named("useGraphPathsQuery")).toHaveLength(1);
    await user.keyboard("{Escape}");
    await settle();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(fireEvent.keyDown(document.body, { key: "2", ctrlKey: true })).toBe(true);
    expect(fireEvent.keyDown(document.body, { key: "2", altKey: true })).toBe(true);
    expect(fireEvent.keyDown(document.body, { key: "2", metaKey: true })).toBe(true);
    expect(urlNow().path).toBe(0);
  });

  it("the inspector lists the chosen path's steps", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const steps = () => [...s.container.querySelectorAll<HTMLElement>("[data-path-step]")].map((x) => x.dataset.pathStep);
    expect(steps()).toEqual(["task:A", "card:M1", "task:B"]);
    expect(s.container.textContent).toContain(t("graphPath.steps", { count: 2 }));
    fireEvent.keyDown(document.body, { key: "2" });
    expect(steps()).toEqual(["task:A", "file:M2", "card:M3", "task:B"]);
    expect(s.container.textContent).toContain(t("graphPath.steps", { count: 3 }));
  });

  it("a failed read is an error banner, never no connection or an empty picture", async () => {
    const s = mount(START, () => failure("the graph is busy", "INTERNAL"));
    await settle();
    expect(s.container.querySelector(".ah-banner")?.textContent).toContain("the graph is busy");
    expect(s.container.textContent).not.toContain("No connection");
    expect(s.container.textContent).not.toContain("is not in the graph");
  });

  it("NOT_FOUND is not in the graph only for the exact node message; any other is a banner", async () => {
    const one = mount(START, () => failure("node task:B does not exist", "NOT_FOUND"));
    await settle();
    expect(one.container.textContent).toContain(t("graphFrame.notFound", { ref: "task:B" }));
    expect(one.container.querySelector(".ah-banner")).toBeNull();
    cleanup();
    const two = mount(START, () => failure("project GONE does not exist", "NOT_FOUND"));
    await settle();
    expect(two.container.querySelector(".ah-banner")?.textContent).toContain("project GONE does not exist");
    expect(two.container.textContent).not.toContain("is not in the graph");
  });
});

describe("Path mode, further cases", () => {
  it("the zoom controls are not there: Path has one level, and Ctrl + wheel changes nothing", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    expect(s.container.querySelector(".ah-zoom")).toBeNull();
    fireEvent.wheel(s.container.querySelector("[data-graph-canvas]")!, { deltaY: 100, ctrlKey: true });
    expect(urlNow().level).toBe("near");
  });

  it("both ends the same node asks for another end and sends nothing", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const user = userEvent.setup({ delay: null });
    const b = s.el("task:B")!;
    await user.click(b);
    b.focus();
    await user.keyboard("{Enter}");
    await settle();
    expect(urlNow()).toMatchObject({ focus: "task:B", to: "task:B" });
    expect(s.container.textContent).toContain(t("graphPath.needTo"));
    expect(s.container.querySelector(".ah-banner")).toBeNull();
    expect(s.container.querySelector(".ah-diagram")).toBeNull();
    expect(s.hub.named("useGraphPathsQuery")).toHaveLength(1);
    cleanup();
    const direct = mount("/graph?focus=task:B&mode=p&to=task:B", () => pathsAnswer(threePaths()));
    await settle();
    expect(direct.container.textContent).toContain(t("graphPath.needTo"));
    expect(direct.hub.named("useGraphPathsQuery")).toHaveLength(0);
  });

  it("with no path the footer is gone", async () => {
    const s = mount(START, () => pathsAnswer(noPath()));
    await settle();
    expect(s.container.textContent).toContain("No connection within 6 steps");
    expect(s.container.querySelector("[data-graph-footer]")).toBeNull();
  });

  it("the steps stay above the selected node's inspector, the selected step marked", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const user = userEvent.setup({ delay: null });
    expect(s.container.querySelector('section[aria-label="' + t("graphInspector.title") + '"]')).toBeNull();
    await user.click(s.container.querySelector<HTMLElement>('[data-path-step="card:M1"]')!);
    expect(urlNow().selected).toBe("card:M1");
    expect(s.container.querySelector('[data-path-step="card:M1"]')?.getAttribute("aria-current")).toBe("true");
    expect(s.container.querySelectorAll("[data-path-step]")).toHaveLength(3);
    expect(s.container.querySelector('section[aria-label="' + t("graphInspector.title") + '"]')).not.toBeNull();
  });

  it("the caption describes both disabled fieldsets", async () => {
    const s = mount(START, () => pathsAnswer(threePaths()));
    await drawn(s.container);
    const caption = s.container.querySelector<HTMLElement>("[data-path-caption]")!;
    expect(caption.textContent).toBe("Path shows every step");
    const sets = [...s.container.querySelectorAll("fieldset.ah-graph__filter")];
    expect(sets).toHaveLength(2);
    expect(sets.map((x) => x.getAttribute("aria-describedby"))).toEqual([caption.id, caption.id]);
  });
});

describe("Path mode, live changes", () => {
  const graphEvent = (seq: number) => ({ seq, truncated: false, entity: "graph-edge", entityId: seq, op: "update", at: "2026-10-10T10:00:00Z", agent: null, session: null });

  it("a change raises the pill with its count, one request at a time; Refresh draws the held answer", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    try {
      const more = (): PathsData => ({ ...threePaths(), others: [...threePaths().others, we("o3", "card:M1", "skill:M4", "relates")] });
      let call = 0;
      const s = mount(START, () => pathsAnswer(call++ === 0 ? threePaths() : more()));
      for (let i = 0; i < 50 && !s.container.querySelector(".ah-diagram"); i++) await act(() => vi.advanceTimersByTimeAsync(10));
      const footer = () => s.container.querySelector("[data-graph-footer] .ah-graph__footer-line")?.textContent;
      expect(footer()).toBe("6 nodes · 9 edges · 2 off the path");
      for (let i = 1; i <= 4; i++) {
        act(() => changeBus.emit(graphEvent(i)));
        await act(() => vi.advanceTimersByTimeAsync(200));
      }
      expect(s.hub.named("useGraphPathsQuery")).toHaveLength(1);
      await act(() => vi.advanceTimersByTimeAsync(1_100));
      expect(s.hub.named("useGraphPathsQuery")).toHaveLength(2);
      expect(s.container.querySelector("[data-graph-changed]")?.textContent).toBe(t("graphFrame.changed", { count: 1 }));
      expect(footer()).toBe("6 nodes · 9 edges · 2 off the path");
      fireEvent.click(s.container.querySelector("[data-graph-changed]")!);
      expect(s.container.querySelector("[data-graph-changed]")).toBeNull();
      expect(footer()).toBe("6 nodes · 10 edges · 3 off the path");
      act(() => changeBus.emit(graphEvent(9)));
      await act(() => vi.advanceTimersByTimeAsync(1_100));
      expect(s.hub.named("useGraphPathsQuery")).toHaveLength(3);
      expect(s.container.querySelector("[data-graph-changed]")).toBeNull();
    } finally {
      cleanup();
      vi.useRealTimers();
    }
  });
});

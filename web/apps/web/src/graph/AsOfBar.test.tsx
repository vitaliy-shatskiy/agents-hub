// @vitest-environment jsdom
import { act, cleanup, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { parseGraphUrl } from "@agentshub/core/graph/url";
import { walkF } from "@agentshub/core/graph/testing/walks";
import type { WalkData } from "@agentshub/core/graph/view";
import { location$, navigate } from "../routes";
import { changeBus } from "../shell/changeBus";
import { fakeHub } from "../tasks/fakeHub";
import { GraphScreen } from "./GraphScreen";

vi.mock("../ui/diagram/measure", () => ({
  createPlateMeasurer: () => Promise.resolve((text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0)),
}));

interface AsOf {
  at: string;
  addedNodes: number;
  removedNodes: number;
  addedEdges: number;
  removedEdges: number;
  atLeast: boolean;
  before: string[];
  after: string[];
}

const AT = "2026-10-09T12:30:00.000Z";
const asOfOf = (o: Partial<AsOf> = {}): AsOf => ({ at: AT, addedNodes: 3, removedNodes: 1, addedEdges: 5, removedEdges: 2, atLeast: false, before: [], after: [], ...o });

/** `asOf` is null without the variable, as the server answers. */
function answer(w: WalkData, asOf: AsOf | null) {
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
        asOf,
      },
    },
  };
}

const waitingAnswer = { data: { waitingForMe: { totalCount: 0, pageInfo: { hasNextPage: false, endCursor: null }, edges: [] } } };
const frame = (s: { left?: ReactNode; main: ReactNode; right?: ReactNode }) => (
  <div>
    {s.left}
    {s.main}
    {s.right}
  </div>
);

/** Every `graphWalk` with `asOf` answers `asOfFor(asOf)`; one without answers null. */
function mount(at: string, asOfFor: (at: string) => AsOf = (x) => asOfOf({ at: x })) {
  const hub = fakeHub({
    useGraphWalkQuery: (v) => {
      const w = { ...walkF(2), focus: String(v.focus) };
      const focusIn = w.nodes.some((n) => n.ref === w.focus) ? w : { ...w, focus: "task:F" };
      return answer(focusIn, typeof v.asOf === "string" ? asOfFor(v.asOf) : null);
    },
    WaitingIslandQuery: () => waitingAnswer,
    GraphInspectorQuery: () => ({ data: { graphNode: null } }),
  });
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
const settle = async (ms = 60, during?: () => void) => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    if (during) act(during);
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
};
const drawn = (root: HTMLElement) => waitFor(() => expect(root.querySelector(".ah-diagram")).not.toBeNull());
const urlNow = () => parseGraphUrl(location$.get().split("?")[1] ?? "");
const walkReads = (hub: ReturnType<typeof fakeHub>) => hub.named("useGraphWalkQuery");
const banner = (root: HTMLElement) => root.querySelector<HTMLElement>("[data-graph-asof]");
const show = (at: string) => formatDateTime(new Date(at));

const START = `/graph?focus=task:F&depth=2&asof=${encodeURIComponent(AT)}`;

beforeEach(() => {
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  navigate("/", true);
});

describe("the graph as of an instant", () => {
  it("the banner's numbers = asOf counts", async () => {
    const s = mount(START);
    await drawn(s.container);
    await waitFor(() => expect(banner(s.container)?.textContent).toContain(t("graphAsof.back")));
    expect(walkReads(s.hub)[0]!.variables.asOf).toBe(AT);
    // The server's counts, never the drawn picture's (10 nodes, 12 edges).
    const counts = t("graphAsof.counts", { addedNodes: 3, addedEdges: 5, removedNodes: 1, removedEdges: 2 });
    expect(banner(s.container)!.textContent).toContain(t("graphAsof.bannerCounts", { at: show(AT), counts }));
    expect(banner(s.container)!.textContent).toContain(show(AT));
    expect(banner(s.container)!.textContent).toMatch(/\d\d\.\d\d\.\d{4} \d\d:\d\d \(read-only\)/);
  });

  it("the banner says at least when the walk then or now was cut to its cap", async () => {
    const s = mount(START, (x) => asOfOf({ at: x, atLeast: true, addedNodes: 7 }));
    await drawn(s.container);
    const counts = t("graphAsof.countsAtLeast", { addedNodes: 7, addedEdges: 5, removedNodes: 1, removedEdges: 2 });
    await waitFor(() => expect(banner(s.container)?.textContent).toContain(counts));
  });

  it("the arrows step through before/after", async () => {
    const earlier = "2026-10-09T11:00:00.000Z";
    const later = "2026-10-09T12:45:00.000Z";
    const s = mount(START, (x) => (x === AT ? asOfOf({ at: x, before: [earlier, "2026-10-08T09:00:00.000Z"], after: [later] }) : asOfOf({ at: x, before: ["2026-10-09T10:00:00.000Z"], after: [AT, later] })));
    await drawn(s.container);
    const prev = await screen.findByRole("button", { name: t("graphAsof.previous") });
    await waitFor(() => expect(prev.hasAttribute("disabled")).toBe(false));
    const length = window.history.length;
    await userEvent.click(prev);
    expect(urlNow().asOf).toBe(earlier);
    expect(window.history.length).toBe(length);
    await drawn(s.container);
    await waitFor(() => expect(banner(s.container)?.textContent).toContain(show(earlier)));
    expect(walkReads(s.hub).at(-1)!.variables.asOf).toBe(earlier);
    const next = screen.getByRole("button", { name: t("graphAsof.next") });
    await waitFor(() => expect(next.hasAttribute("disabled")).toBe(false));
    await userEvent.click(next);
    expect(urlNow().asOf).toBe(AT);
    expect(urlNow().focus).toBe("task:F");
  });

  it("Back to now drops asof from the URL", async () => {
    const s = mount(START);
    await drawn(s.container);
    await waitFor(() => expect(banner(s.container)).not.toBeNull());
    const length = window.history.length;
    await userEvent.click(within(banner(s.container)!).getByRole("button", { name: t("graphAsof.back") }));
    expect(location$.get()).not.toContain("asof");
    expect(urlNow().asOf).toBeNull();
    expect(urlNow().focus).toBe("task:F");
    expect(window.history.length).toBe(length);
    await drawn(s.container);
    await waitFor(() => expect(walkReads(s.hub).at(-1)!.variables.asOf ?? null).toBeNull());
    expect(banner(s.container)).toBeNull();
    expect(screen.getByRole("button", { name: t("graphAsof.now") })).toBeTruthy();
  });

  it("a refocus keeps the instant", async () => {
    const s = mount(START);
    await drawn(s.container);
    const user = userEvent.setup();
    await user.click(s.el("card:A")!);
    await user.keyboard("{Enter}");
    expect(urlNow().focus).toBe("card:A");
    expect(urlNow().asOf).toBe(AT);
    await waitFor(() => expect(walkReads(s.hub).at(-1)!.variables).toMatchObject({ focus: "card:A", asOf: AT }));
    await waitFor(() => expect(banner(s.container)?.textContent).toContain(show(AT)));
  });

  it("a typed moment sets asof; keys typed in the field never reach the explorer", async () => {
    const s = mount("/graph?focus=task:F&depth=2");
    await drawn(s.container);
    expect(banner(s.container)).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: t("graphAsof.now") }));
    const menu = await screen.findByRole("menu");
    const custom = within(menu).getByRole("menuitem", { name: t("graphAsof.custom") });
    await userEvent.click(custom);
    await userEvent.click(custom);
    const dialog = await screen.findByRole("dialog", { name: t("graphAsof.dialog") });
    const input = within(dialog).getByLabelText(t("graphAsof.field"));
    const reads = walkReads(s.hub).length;
    // "1" and "3" are depth keys on the canvas: a leaked key would leave depth 1 and read again.
    await userEvent.type(input, "01.10.2026 13:31");
    await settle();
    expect(urlNow().depth).toBe(2);
    expect(walkReads(s.hub)).toHaveLength(reads);
    await userEvent.click(within(dialog).getByRole("button", { name: t("graphAsof.show") }));
    expect(urlNow().asOf).toBe(new Date(2026, 9, 1, 13, 31).toISOString());
    expect(urlNow().depth).toBe(2);
  });

  it("a digit pressed while the as-of menu is open is the menu's, not the depth's", async () => {
    const s = mount("/graph?focus=task:F&depth=2");
    await drawn(s.container);
    await settle();
    const reads = walkReads(s.hub).length;
    await userEvent.click(screen.getByRole("button", { name: t("graphAsof.now") }));
    await screen.findByRole("menu");
    await userEvent.keyboard("1");
    await userEvent.keyboard("3");
    await settle();
    expect(urlNow().depth).toBe(2);
    expect(walkReads(s.hub)).toHaveLength(reads);
  });

  it("moments that share a minute show their seconds", async () => {
    const at = "2026-10-09T12:30:40.000Z";
    const earlier = "2026-10-09T12:30:10.000Z";
    const s = mount(`/graph?focus=task:F&depth=2&asof=${encodeURIComponent(at)}`, (x) => (x === at ? asOfOf({ at: x, before: [earlier], after: [] }) : asOfOf({ at: x, before: [], after: [at] })));
    await drawn(s.container);
    await waitFor(() => expect(banner(s.container)?.textContent).toContain(formatDateTime(new Date(at), true)));
    expect(screen.getByRole("button", { name: t("graphAsof.at", { at: formatDateTime(new Date(at), true) }) })).toBeTruthy();
    const prev = screen.getByRole("button", { name: t("graphAsof.previous") });
    await userEvent.click(prev);
    expect(urlNow().asOf).toBe(earlier);
    await waitFor(() => expect(banner(s.container)?.textContent).toContain(formatDateTime(new Date(earlier), true)));
    expect(screen.getByRole("button", { name: t("graphAsof.at", { at: formatDateTime(new Date(earlier), true) }) })).toBeTruthy();
  });

  it("entering Path drops the moment; back in Neighbourhood the graph is now's", async () => {
    const s = mount(START);
    await drawn(s.container);
    await waitFor(() => expect(banner(s.container)).not.toBeNull());
    await userEvent.click(screen.getByRole("tab", { name: t("graphFrame.mode.path") }));
    expect(urlNow().mode).toBe("path");
    expect(urlNow().asOf).toBeNull();
    expect(banner(s.container)).toBeNull();
    await userEvent.click(screen.getByRole("tab", { name: t("graphFrame.mode.neighbourhood") }));
    expect(urlNow().mode).toBe("neighbourhood");
    expect(urlNow().asOf).toBeNull();
    await drawn(s.container);
    await waitFor(() => expect(walkReads(s.hub).at(-1)!.variables.asOf ?? null).toBeNull());
    expect(banner(s.container)).toBeNull();
    expect(screen.getByRole("button", { name: t("graphAsof.now") })).toBeTruthy();
  });

  it("no pill while as of: the past does not change, events start no refetch", async () => {
    const s = mount(START);
    await drawn(s.container);
    await settle();
    const reads = walkReads(s.hub).length;
    await settle(1_200, () => changeBus.emit({ seq: 1, truncated: false, entity: "graph-edge", entityId: 1, op: "update", at: "2026-10-10T10:00:00Z", agent: null, session: null }));
    expect(walkReads(s.hub)).toHaveLength(reads);
    expect(s.container.querySelector("[data-graph-changed]")).toBeNull();
  });
});

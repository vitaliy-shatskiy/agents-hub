import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { location$, navigate, placeOf } from "../routes";
import { changeBus } from "../shell/changeBus";
import { projectList } from "../shell/ProjectSwitcher";
import { reachable } from "../state";
import { deferred, fakeHub, type HubHandlers } from "../tasks/fakeHub";
import { cardViews, closeFactTab, factTabs } from "./tabs";
import { FactsScreen } from "./FactsScreen";

const sandbox = { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true };
const orbit = { id: "P-OR", key: "OR", name: "Orbit API", colourSlot: 5, work: true, confirmed: true };
const projectsAnswer = { data: { projects: { edges: [{ node: sandbox }, { node: orbit }], pageInfo: { hasNextPage: false } } } };
const treeAnswer = { data: { memoryCards: { totalCount: 0, items: [] }, factCounts: { total: 0, byGroup: [], stale: 0, needsCheck: 0, conflicts: 0, fileOwned: 0, personalShown: 0, retired: 0 } } };
const stamp = (n: number) => `2026-10-09T10:${String(n % 60).padStart(2, "0")}:00Z`;

const fact = (n: number, o: Record<string, unknown> = {}) => ({
  __typename: "Fact",
  id: `F${n}`,
  displayId: `F-${n}`,
  type: "PROJECT",
  kind: null,
  text: `Fact ${n} text`,
  why: null,
  howToApply: null,
  orgName: "Personal",
  work: false,
  project: sandbox,
  source: { kind: "file", ref: "deploy/hub.json" },
  verifiedAt: "2026-10-01T08:00:00Z",
  freshness: "FRESH",
  staleReasons: [] as string[],
  needsCheck: false,
  checkId: null,
  owner: "HUB",
  fileOwnedPath: null,
  cardCount: 1,
  revision: 1,
  cards: [{ id: "C1", slug: "sandbox-notes" }],
  retireReason: null,
  conflict: null,
  ...o,
});
const key = (n: number, stale = false) => ({ stale, updatedAt: stamp(n), rowId: n, ordinal: n });
const edge = (n: number, o: Record<string, unknown> = {}, group = "OWN") => ({ cursor: `c${n}`, group, orderKey: key(n, o.freshness === "CHECK"), node: fact(n, o) });
const stale = (n: number, o: Record<string, unknown> = {}) => edge(n, { freshness: "CHECK", staleReasons: ["deploy/hub.json changed in 3f2a1c0"], ...o });
const counts = (o: Record<string, unknown> = {}) => ({ total: 0, byGroup: [{ group: "OWN", count: 0 }], stale: 0, needsCheck: 0, conflicts: 0, fileOwned: 0, personalShown: 0, retired: 0, ...o });
const listAnswer = (edges: unknown[], own: number, more = false, c: Record<string, unknown> = {}) => ({
  data: {
    factCounts: counts({ total: own, byGroup: [{ group: "OWN", count: own }], ...c }),
    facts: { edges, pageInfo: { endCursor: more ? "end" : null, hasNextPage: more } },
  },
});
const many = (n: number) => Array.from({ length: n }, (_, i) => edge(n - i));

const liveFact = (n: number, o: { matches?: boolean; supersededBy?: number; group?: string; stale?: boolean; fact?: Record<string, unknown> } = {}) => ({
  matches: o.matches ?? true,
  group: o.group ?? "OWN",
  orderKey: key(n, o.stale ?? false),
  fact: { ...fact(n, o.fact), supersededBy: o.supersededBy ? { id: `F${o.supersededBy}` } : null },
});
const liveAnswer = (facts: unknown[], own: number, truncated = false) => ({
  data: { changedFacts: { untilSeq: 9, truncated, facts }, memoryCards: { totalCount: 0, items: [] }, factCounts: counts({ total: own, byGroup: [{ group: "OWN", count: own }] }) },
});
const factEvent = (seq: number) => ({ seq, truncated: false, entity: "fact", entityId: 1, op: "update", at: "2026-10-09T10:00:00Z", agent: null, session: null });
const verified = (n: number) => ({ id: `F${n}`, revision: 2, verifiedAt: "2026-10-10T09:00:00Z", freshness: "FRESH", staleReasons: [], checkId: null });

const rowEl = (id: string) => document.querySelector<HTMLElement>(`[data-row="${id}"]`);
const rowIds = () => [...document.querySelectorAll<HTMLElement>("tbody tr[data-row]")].map((r) => r.dataset.row);

let hub: ReturnType<typeof fakeHub>;
function renderScreen(loc: string, extra: HubHandlers = {}, listHandler: HubHandlers["x"] = () => listAnswer([stale(1), stale(2), edge(3)], 3, false, { stale: 2 })) {
  hub = fakeHub({
    FactsScreenQuery: () => ({ data: { memoryEnabled: true } }),
    FactTreeQuery: (v) => ({ data: { ...treeAnswer.data, factCounts: (listHandler(v) as ReturnType<typeof listAnswer>).data.factCounts } }),
    ProjectSwitcherQuery: () => projectsAnswer,
    FactInspectorQuery: () => ({ data: { fact: null } }),
    FactListQuery: listHandler,
    LiveFactsQuery: () => liveAnswer([], 3),
    ...extra,
  });
  navigate(loc, true);
  return render(
    <FactsScreen place={placeOf(loc)}>
      {(s) => (
        <div>
          {s.left}
          {s.main}
          {s.right}
        </div>
      )}
    </FactsScreen>,
    { wrapper: hub.wrapper },
  );
}

function stubWidth(w: number) {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      constructor(private cb: ResizeObserverCallback) {}
      observe() {
        setTimeout(() => this.cb([{ contentRect: { width: w } } as ResizeObserverEntry], this as unknown as ResizeObserver), 0);
      }
      disconnect() {}
      unobserve() {}
    },
  );
}

const select = async (id: string) => {
  const row = await waitFor(() => {
    const r = rowEl(id);
    expect(r).toBeTruthy();
    return r!;
  });
  await userEvent.click(within(row).getByText(new RegExp(`^Fact ${id.slice(1)} text`)));
  await waitFor(() => expect(row.getAttribute("aria-selected")).toBe("true"));
  return row;
};
const chip = (row: HTMLElement) => row.querySelector<HTMLElement>(".ah-chip--fresh-check, .ah-chip--fresh-fresh, .ah-chip--fresh-retired");

beforeEach(() => {
  projectList.set(null);
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  navigate("/", true);
  for (const x of factTabs.get().open) closeFactTab(x.id);
});

describe("FactList footer", () => {
  it("footer = rows = total: 100 rows of 412, then the end", async () => {
    const first = renderScreen("/facts?project=DEMO", {}, () => listAnswer(many(100), 412, true));
    await screen.findByText("100 of 412 facts · DemoSandbox · more rows load on scroll", {}, { timeout: 3000 });
    expect(rowIds()).toHaveLength(100);
    first.unmount();
    // 101 rows: past one page of 100 is the point, and jsdom draws hundreds slowly.
    renderScreen("/facts?project=DEMO", {}, () => listAnswer(many(101), 101));
    await screen.findByText("101 of 101 facts · DemoSandbox", {}, { timeout: 3000 });
    expect(rowIds()).toHaveLength(101);
  });

  it("keyset scroll: the end of page 1 asks for `after`, two pages join with no duplicate and no gap", async () => {
    // jsdom has no scrolling: the end of the loaded rows is in view at once.
    vi.stubGlobal(
      "IntersectionObserver",
      class {
        constructor(private cb: IntersectionObserverCallback) {}
        observe(el: Element) {
          setTimeout(() => this.cb([{ isIntersecting: true, target: el } as IntersectionObserverEntry], this as unknown as IntersectionObserver), 0);
        }
        disconnect() {}
        unobserve() {}
      },
    );
    // 105 rows rather than hundreds, to keep the test fast.
    const all = many(105);
    renderScreen("/facts?project=DEMO", { FactListPaginationQuery: (v) => (v.after === "end" ? listAnswer(all.slice(100), 105) : listAnswer([], 105)) }, () => listAnswer(all.slice(0, 100), 105, true));
    await screen.findByText("105 of 105 facts · DemoSandbox", {}, { timeout: 3000 });
    const pages = hub.named("FactListPaginationQuery");
    expect(pages).toHaveLength(1);
    expect(pages[0]!.variables).toMatchObject({ after: "end", first: 100 });
    const ids = rowIds();
    expect(ids).toEqual(Array.from({ length: 105 }, (_, i) => `F${105 - i}`));
    expect(new Set(ids).size).toBe(105);
  });

  it("a card scope lists in file order, else stale first", async () => {
    const first = renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(hub.named("FactListQuery")[0]!.variables.orderBy).toBe("STALE_FIRST");
    expect(hub.named("FactListQuery")[0]!.variables.filter).toMatchObject({ scope: { project: "DEMO" }, personal: true, includeRetired: false, staleOnly: false });
    first.unmount();
    renderScreen("/facts?project=DEMO&card=C1");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(hub.named("FactListQuery")[0]!.variables.orderBy).toBe("CARD_ORDER");
  });
});

describe("FactList partial read", () => {
  it("a read whose counts are not in the store shows the rows, never a crash on `stale`", async () => {
    // Relay hands a field it has no record for as undefined: this answer leaves `factCounts` out, so the store has
    // rows and no counts.
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    renderScreen("/facts?project=DEMO", { FactTreeQuery: () => ({ data: { memoryCards: treeAnswer.data.memoryCards } }) }, () => {
      const { factCounts: _gone, ...rest } = listAnswer([stale(1), edge(2)], 2).data;
      return { data: rest };
    });
    const caught = () => errors.mock.calls.filter((c) => c[0] === "FactList").map((c) => String(c[1]));
    await waitFor(() => expect({ rows: rowIds(), caught: caught() }).toEqual({ rows: ["F1", "F2"], caught: [] }));
    const foot = screen.getByRole("grid").querySelector("tfoot")!.textContent;
    expect(foot).toContain("2 facts · DemoSandbox");
    expect(foot).not.toMatch(/\d+ of \d+/);
  });
});

describe("FactList rows", () => {
  it("stale rows first with check: the chip carries the reason as its tooltip", async () => {
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(rowIds()).toEqual(["F1", "F2", "F3"]);
    for (const id of ["F1", "F2"]) {
      const c = chip(rowEl(id)!)!;
      expect(c.className).toContain("ah-chip--fresh-check");
      expect(c.textContent).toBe("check");
      expect(c.title).toBe("deploy/hub.json changed in 3f2a1c0");
    }
    expect(chip(rowEl("F3")!)!.className).toContain("ah-chip--quiet");
  });

  it("the columns: type with its kind under it, card, project, verified; Source is out until the columns menu puts it back", async () => {
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { kind: "decision", verifiedAt: "2026-10-01T08:05:00" })], 1));
    await screen.findByText("1 of 1 fact · DemoSandbox");
    const row = rowEl("F1")!;
    expect(row.textContent).toContain("project");
    expect(row.textContent).toContain("decision");
    expect(row.textContent).toContain("sandbox-notes");
    expect(row.textContent).not.toContain("deploy/hub.json");
    expect(row.textContent).toContain("01.10.2026 08:05");
    expect(within(row).getByText("DemoSandbox")).toBeTruthy();
    expect(row.querySelector(".ah-tag")!.textContent).toBe("project");
    expect(row.querySelector(".ah-facts__sub")!.textContent).toBe("decision");
    expect(row.querySelector(".ah-mono")!.textContent).toBe("sandbox-notes");
  });

  it("the text renders its inline marks as elements, never as HTML", async () => {
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { text: "Run `aghub reindex` per **[[deploy-notes]]** <img src=x onerror=alert(1)>" })], 1));
    await screen.findByText("1 of 1 fact · DemoSandbox");
    const row = rowEl("F1")!;
    expect(row.querySelector(".ah-inline code")!.textContent).toBe("aghub reindex");
    expect(row.querySelector(".ah-inline strong")!.textContent).toBe("[[deploy-notes]]");
    expect(row.querySelector("img")).toBeNull();
    expect(row.textContent).toContain("<img src=x onerror=alert(1)>");
    expect(row.textContent).not.toContain("`");
  });

  it("a fact of no card says none; one in several cards says how many more", async () => {
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { cards: [], cardCount: 0 }), edge(2, { cardCount: 3 })], 2));
    await screen.findByText("2 of 2 facts · DemoSandbox");
    expect(rowEl("F1")!.textContent).toContain("none");
    expect(rowEl("F2")!.querySelector(".ah-facts__sub")!.textContent).toBe("+2 more");
  });

  it("a Source column put back is kept per browser (aghub.layout.v1.facts.list)", async () => {
    localStorage.setItem("aghub.layout.v1.facts.list", JSON.stringify({ cols: { source: "show" } }));
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { kind: "decision", verifiedAt: "2026-10-01T08:05:00" })], 1));
    await screen.findByText("1 of 1 fact · DemoSandbox");
    expect(rowEl("F1")!.textContent).toContain("deploy/hub.json");
  });

  it("a fact never verified says so", async () => {
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { verifiedAt: null })], 1));
    await screen.findByText("1 of 1 fact · DemoSandbox");
    expect(rowEl("F1")!.textContent).toContain("never");
  });

  it("a conflict chip sits under the state", async () => {
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { conflict: { id: "X1" } }), edge(2)], 2));
    await screen.findByText("2 of 2 facts · DemoSandbox");
    expect(within(rowEl("F1")!).getByText("conflict")).toBeTruthy();
    expect(within(rowEl("F2")!).queryByText("conflict")).toBeNull();
  });

  it("a file-owned row has the lock and its reason", async () => {
    renderScreen("/facts?project=DEMO", {}, () => listAnswer([edge(1, { owner: "FILE", fileOwnedPath: "C:/m/sandbox-notes.md" }), edge(2)], 2));
    await screen.findByText("2 of 2 facts · DemoSandbox");
    const lock = rowEl("F1")!.querySelector<HTMLElement>(".ah-facts__lock")!;
    expect(lock).toBeTruthy();
    expect(lock.title).toBe("This directory is still file-owned. Edit C:/m/sandbox-notes.md.");
    expect(lock.nextSibling?.textContent).toBe("sandbox-notes");
    expect(rowEl("F2")!.querySelector(".ah-facts__lock")).toBeNull();
  });

  it("groups in order with their counts: own, the organisation, personal shown here", async () => {
    renderScreen("/facts?project=OR", {}, () => ({
      data: {
        factCounts: counts({
          total: 19,
          byGroup: [
            { group: "OWN", count: 2 },
            { group: "ORGANISATION", count: 4 },
            { group: "PERSONAL", count: 13 },
          ],
        }),
        facts: {
          edges: [edge(1, { project: orbit }), edge(2, { project: orbit }), edge(3, { orgName: "Orbit", work: true, project: null }, "ORGANISATION"), edge(4, { type: "USER", project: null }, "PERSONAL")],
          pageInfo: { endCursor: null, hasNextPage: false },
        },
      },
    }));
    await screen.findByText("2 of 2 facts · 4 organisation · 13 personal shown here · Orbit API");
    const heads = [...document.querySelectorAll("tr.ah-table__group th")];
    expect(heads.map((h) => h.childNodes[0]!.textContent)).toEqual(["Orbit API", "Organisation: Orbit", "Personal, shown here"]);
    expect(heads.map((h) => h.querySelector(".ah-badge")!.textContent)).toEqual(["2", "4", "13"]);
    expect(rowIds()).toEqual(["F1", "F2", "F3", "F4"]);
    expect(within(rowEl("F3")!).getByText("Orbit")).toBeTruthy();
    expect(rowEl("F3")!.textContent).toContain("Work");
    expect(rowEl("F4")!.textContent).toContain("personal");
  });

  it("a single group has no head", async () => {
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(document.querySelectorAll("tr.ah-table__group")).toHaveLength(0);
  });

  it("columns leave in the specified order (container 950 px): source, project gone, text >= 300", async () => {
    stubWidth(950);
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    await waitFor(() => expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual(["State", "Text", "Type", "Card", "Verified", "1"]));
    // jsdom does no layout: measured are the widths the table renders for its fixed columns.
    const fixed = [...document.querySelectorAll<HTMLElement>("thead th")].reduce((sum, th) => sum + (parseFloat(th.style.width) || 0), 0);
    expect(fixed).toBeGreaterThan(0);
    expect(950 - fixed).toBeGreaterThanOrEqual(300);
  });

  it("at 1920 px's table (1180 px) every default column stays, as in the frame (Source is out by default)", async () => {
    stubWidth(1180);
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    await waitFor(() => expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual(["State", "Text", "Type", "Card", "Project", "Verified", ""]));
  });
});

describe("FactList chips and filter", () => {
  it("chips say what they would leave: Stale 6 while off; on, the footer total is 6", async () => {
    renderScreen("/facts?project=DEMO", {}, (v) => {
      const on = (v.filter as { staleOnly: boolean }).staleOnly;
      return on
        ? listAnswer(
            [1, 2, 3, 4, 5, 6].map((n) => stale(n)),
            6,
            false,
            { stale: 6 },
          )
        : listAnswer([...[1, 2, 3, 4, 5, 6].map((n) => stale(n)), ...[7, 8, 9, 10, 11, 12].map((n) => edge(n))], 12, false, { stale: 6 });
    });
    await screen.findByText("12 of 12 facts · DemoSandbox");
    const chipButton = await screen.findByRole("button", { name: "Stale 6" });
    expect(chipButton.getAttribute("aria-pressed")).toBe("false");
    await userEvent.click(chipButton);
    await screen.findByText("6 of 6 facts · DemoSandbox");
    expect(location$.get()).toContain("stale=1");
    expect(hub.named("FactListQuery").at(-1)!.variables.filter).toMatchObject({ staleOnly: true });
    expect(screen.getByRole("button", { name: "Stale 6" }).getAttribute("aria-pressed")).toBe("true");
  });
});

const personalOn = (v: Record<string, unknown>) => (v.filter as { personal: boolean }).personal;
const withPersonal: HubHandlers["x"] = (v) =>
  personalOn(v)
    ? {
        data: {
          factCounts: counts({
            total: 16,
            byGroup: [
              { group: "OWN", count: 3 },
              { group: "PERSONAL", count: 13 },
            ],
            stale: 2,
            personalShown: 13,
          }),
          facts: { edges: [stale(1), stale(2), edge(3), edge(4, { type: "USER", project: null }, "PERSONAL")], pageInfo: { endCursor: null, hasNextPage: false } },
        },
      }
    : listAnswer([stale(1), stale(2), edge(3)], 3, false, { stale: 2 });
const liveUnder = (facts: unknown[], own: number) => (v: Record<string, unknown>) => ({
  data: {
    changedFacts: { untilSeq: 9, truncated: false, facts },
    memoryCards: { totalCount: 0, items: [] },
    factCounts: personalOn(v)
      ? counts({
          total: own + 13,
          byGroup: [
            { group: "OWN", count: own },
            { group: "PERSONAL", count: 13 },
          ],
          personalShown: 13,
        })
      : counts({ total: own, byGroup: [{ group: "OWN", count: own }] }),
  },
});
/** Runs pending answers and timers within `ms` on fake time, then hands the clock back (userEvent needs real
 * timers). */
const settle = async (ms = 100) => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
};

describe("FactList Org = Work", () => {
  it("with Org = Work in the toolbar the personal chip is gone and the request leaves personal out", async () => {
    renderScreen("/facts?project=DEMO&org=work", {}, withPersonal);
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(screen.queryByRole("button", { name: /^Personal/ })).toBeNull();
    expect(hub.named("FactListQuery")[0]!.variables.filter).toMatchObject({ personal: false });
    expect(rowIds()).toEqual(["F1", "F2", "F3"]);
    expect(screen.queryByText("Personal, shown here")).toBeNull();
  });

  it("list, tree, live request and footer read one filter: after a live retire the counts agree", async () => {
    const { container } = renderScreen("/facts?project=DEMO&org=work", { LiveFactsQuery: liveUnder([liveFact(3, { matches: false, fact: { freshness: "RETIRED", retireReason: "gone" } })], 2) }, withPersonal);
    await screen.findByText("3 of 3 facts · DemoSandbox");
    for (const op of ["FactListQuery", "FactTreeQuery"]) expect(hub.named(op)[0]!.variables.filter).toMatchObject({ personal: false });
    act(() => changeBus.emit(factEvent(1)));
    await screen.findByText("2 of 2 facts · DemoSandbox", {}, { timeout: 3000 });
    expect(hub.named("LiveFactsQuery").at(-1)!.variables.filter).toMatchObject({ personal: false });
    expect(container.querySelector('[data-node="p:DEMO"] .ah-badge')?.textContent).toBe("2");
    expect(location$.get()).not.toContain("personal=0");
  });

  it("Org = Work relies on `matches`: a personal fact the hub says does not match stays out, a loaded row reported PERSONAL leaves", async () => {
    renderScreen(
      "/facts?project=DEMO&org=work",
      // F4 is personal and filtered out. F3 became personal: it stays dimmed and leaves the shown count, whatever
      // group its change names.
      { LiveFactsQuery: liveUnder([liveFact(4, { matches: false, group: "PERSONAL", fact: { type: "USER", project: null } }), liveFact(3, { matches: false, group: "PERSONAL", fact: { type: "USER", project: null } })], 2) },
      withPersonal,
    );
    await screen.findByText("3 of 3 facts · DemoSandbox");
    act(() => changeBus.emit(factEvent(1)));
    await screen.findByText("2 of 2 facts · DemoSandbox", {}, { timeout: 3000 });
    await waitFor(() => expect(rowEl("F3")!.className).toContain("ah-row--out"));
    expect(rowIds()).toEqual(["F1", "F2", "F3"]);
    expect(screen.queryByText("Personal, shown here")).toBeNull();
  });

  it("Org = Work has no rule of its own beside `matches`: a personal fact the hub says matches comes in", async () => {
    renderScreen("/facts?project=DEMO&org=work", { LiveFactsQuery: liveUnder([liveFact(20, { matches: true, group: "PERSONAL", fact: { type: "USER", project: null } })], 4) }, withPersonal);
    await screen.findByText("3 of 3 facts · DemoSandbox");
    await userEvent.hover(screen.getByRole("grid"));
    act(() => changeBus.emit(factEvent(1)));
    expect((await screen.findByRole("button", { name: "1 new fact: show it" }, { timeout: 3000 })).textContent).toBe("1 new");
  });

  it("without it the personal chip is there and the request asks for personal facts", async () => {
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(screen.getByRole("button", { name: /^Personal: shown/ })).toBeTruthy();
    expect(hub.named("FactListQuery")[0]!.variables.filter).toMatchObject({ personal: true });
  });
});

describe("FactList row actions", () => {
  it("M marks verified and the chip goes", async () => {
    renderScreen("/facts?project=DEMO", { FactListVerifyMutation: () => ({ data: { markFactVerified: verified(1) } }) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    const row = await select("F1");
    await userEvent.keyboard("m");
    await waitFor(() => expect(chip(row)!.className).toContain("ah-chip--fresh-fresh"));
    expect(hub.named("FactListVerifyMutation").map((c) => c.variables)).toEqual([{ id: "F1" }]);
    expect(chip(rowEl("F2")!)!.className).toContain("ah-chip--fresh-check");
    // M by its physical key on a Cyrillic layout.
    await select("F2");
    fireEvent.keyDown(document.activeElement ?? document.body, { key: "ь", code: "KeyM" });
    await waitFor(() => expect(hub.named("FactListVerifyMutation").map((c) => c.variables)).toEqual([{ id: "F1" }, { id: "F2" }]));
  });

  it("M: an error brings the chip back", async () => {
    const answer = deferred<unknown>();
    renderScreen("/facts?project=DEMO", { FactListVerifyMutation: () => answer.promise });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    const row = await select("F1");
    await userEvent.keyboard("m");
    await waitFor(() => expect(chip(row)!.className).toContain("ah-chip--fresh-fresh"));
    await actAsync(() => answer.resolve({ errors: [{ message: "the hub refused it", extensions: { code: "REFUSED" } }], data: null }));
    await waitFor(() => expect(chip(row)!.className).toContain("ah-chip--fresh-check"));
    expect(chip(row)!.title).toBe("deploy/hub.json changed in 3f2a1c0");
    expect(within(row).getByText("the hub refused it")).toBeTruthy();
  });

  it("C runs the check: 'check holds' stays in the row until the next key", async () => {
    renderScreen("/facts?project=DEMO", { FactListCheckMutation: () => ({ data: { runFactCheck: { holds: true, detail: "port 18960 answers", fact: verified(1) } } }) }, () =>
      listAnswer([stale(1, { checkId: "hub-port" }), edge(2)], 2, false, { stale: 1 }),
    );
    await screen.findByText("2 of 2 facts · DemoSandbox");
    const row = await select("F1");
    await userEvent.keyboard("c");
    await within(row).findByText("check holds");
    expect(hub.named("FactListCheckMutation").map((c) => c.variables)).toEqual([{ id: "F1" }]);
    await userEvent.keyboard("{ArrowDown}");
    await waitFor(() => expect(within(row).queryByText("check holds")).toBeNull());
  });

  it("C: a check that does not hold shows its detail", async () => {
    renderScreen(
      "/facts?project=DEMO",
      { FactListCheckMutation: () => ({ data: { runFactCheck: { holds: false, detail: "port 18960 refused the connection", fact: { ...verified(1), freshness: "CHECK", staleReasons: ["check failed"] } } } }) },
      () => listAnswer([stale(1, { checkId: "hub-port" })], 1, false, { stale: 1 }),
    );
    await screen.findByText("1 of 1 fact · DemoSandbox");
    const row = await select("F1");
    await userEvent.keyboard("c");
    await within(row).findByText("port 18960 refused the connection");
  });

  it("M on a focused filter chip does nothing: the toolbar is not the list", async () => {
    renderScreen("/facts?project=DEMO", { FactListVerifyMutation: () => ({ data: { markFactVerified: verified(1) } }) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    const row = await select("F1");
    act(() => screen.getByRole("button", { name: "Stale 2" }).focus());
    await userEvent.keyboard("m");
    await settle();
    expect(hub.named("FactListVerifyMutation")).toEqual([]);
    expect(chip(row)!.className).toContain("ah-chip--fresh-check");
  });

  it("C does nothing on a fact without a check", async () => {
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    await select("F1");
    await userEvent.keyboard("c");
    expect(hub.named("FactListCheckMutation")).toEqual([]);
  });

  it("a right click opens the menu: open, the card file, mark verified, run check, copy id", async () => {
    const copy = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: copy } });
    renderScreen("/facts?project=DEMO", { FactListVerifyMutation: () => ({ data: { markFactVerified: verified(1) } }) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    fireEvent.contextMenu(within(rowEl("F1")!).getByText("Fact 1 text"));
    const menu = await screen.findByRole("menu", { name: "Fact actions" });
    expect(
      within(menu)
        .getAllByRole("menuitem")
        .map((i) => i.textContent),
    ).toEqual(["Open fact", "Open the card file", "Mark verified", "Run check", "Copy id"]);
    expect(within(menu).getByRole("menuitem", { name: "Run check" }).getAttribute("aria-disabled")).toBe("true");
    const item = within(menu).getByRole("menuitem", { name: "Mark verified" });
    await userEvent.click(item);
    await userEvent.click(item);
    await waitFor(() => expect(hub.named("FactListVerifyMutation")).toHaveLength(1));
  });

  it("the menu opens the card file and copies the id; Shift+F10 opens it from the keyboard", async () => {
    const copy = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: copy } });
    renderScreen("/facts?project=DEMO");
    await screen.findByText("3 of 3 facts · DemoSandbox");
    const row = await select("F2");
    fireEvent.keyDown(row, { key: "F10", shiftKey: true });
    const menu = await screen.findByRole("menu", { name: "Fact actions" });
    const id = within(menu).getByRole("menuitem", { name: "Copy id" });
    await userEvent.click(id);
    await userEvent.click(id);
    await waitFor(() => expect(copy).toHaveBeenCalledWith("F-2"));
    fireEvent.keyDown(row, { key: "F10", shiftKey: true });
    const again = await screen.findByRole("menu", { name: "Fact actions" });
    const file = within(again).getByRole("menuitem", { name: "Open the card file" });
    await userEvent.click(file);
    await userEvent.click(file);
    await waitFor(() => expect(factTabs.get().active).toBe("card:C1"));
    expect(cardViews.get().C1).toBe("file");
  });
});

// A project whose own group is empty under the stale filter: every row is an organisation fact, read in the project's
// scope.
describe("FactList organisation rows under the stale filter", () => {
  const orgFact = (n: number) => edge(n, { freshness: "CHECK", staleReasons: ["deploy/hub.json changed in 3f2a1c0"], orgName: "Personal", project: null, verifiedAt: null, cards: [] }, "ORGANISATION");
  const orgList = () => ({
    data: {
      factCounts: counts({
        total: 2,
        byGroup: [
          { group: "OWN", count: 0 },
          { group: "ORGANISATION", count: 2 },
        ],
        stale: 2,
      }),
      facts: { edges: [orgFact(1), orgFact(2)], pageInfo: { endCursor: null, hasNextPage: false } },
    },
  });
  const inspected = (o: Record<string, unknown> = {}) => ({ data: { fact: fact(1, { orgName: "Personal", project: null, verifiedAt: null, cards: [], freshness: "CHECK", staleReasons: ["deploy/hub.json changed in 3f2a1c0"], ...o }) } });

  it("the footer counts the shown organisation rows: never '0 of 0 facts' beside them", async () => {
    renderScreen("/facts?project=DEMO&stale=1", {}, orgList);
    await waitFor(() => expect(rowIds()).toEqual(["F1", "F2"]));
    const foot = document.querySelector("tfoot")!.textContent ?? "";
    expect(foot).not.toContain("0 of 0 facts");
    expect(foot).toContain("2 facts · 2 organisation · DemoSandbox");
  });

  it("M turns the chip fresh and the Inspector shows the verified time, without a reload", async () => {
    renderScreen(
      "/facts?project=DEMO&stale=1",
      {
        FactListVerifyMutation: () => ({ data: { markFactVerified: { ...verified(1), revision: 3 } } }),
        FactInspectorQuery: () => inspected(),
        LiveFactsQuery: () => liveAnswer([liveFact(1, { matches: false, group: "ORGANISATION", fact: { orgName: "Personal", project: null, cards: [], verifiedAt: "2026-10-10T09:00:00Z", revision: 3 } })], 0),
      },
      orgList,
    );
    const row = await select("F1");
    const props = () => screen.getByRole("region", { name: "Properties" });
    await waitFor(() => expect(within(props()).getByText("never")).toBeTruthy());
    await userEvent.keyboard("m");
    await waitFor(() => expect(chip(row)!.className).toContain("ah-chip--fresh-fresh"));
    await waitFor(() => expect(within(props()).queryByText("never")).toBeNull());
    act(() => changeBus.emit(factEvent(1)));
    await waitFor(() => expect(rowEl("F1")!.className).toContain("ah-row--out"), { timeout: 3000 });
    expect(chip(rowEl("F1")!)!.className).toContain("ah-chip--fresh-fresh");
    expect(within(props()).queryByText("never")).toBeNull();
  });

  it("a read sent before the mark that answers after it never brings 'check' and 'never' back", async () => {
    // The inspector's first read (slow on a large database) was read before the mark committed.
    let marked = false;
    const slow = deferred<unknown>();
    const reads: unknown[] = [];
    renderScreen(
      "/facts?project=DEMO&stale=1",
      {
        FactListVerifyMutation: () => {
          marked = true;
          return { data: { markFactVerified: { ...verified(1), revision: 3 } } };
        },
        FactInspectorQuery: () => {
          const now = marked ? inspected({ freshness: "FRESH", staleReasons: [], verifiedAt: "2026-10-10T09:00:00Z" }) : inspected();
          reads.push(now);
          return reads.length === 1 ? slow.promise.then(() => now) : now;
        },
      },
      orgList,
    );
    const row = await select("F1");
    await waitFor(() => expect(reads).toHaveLength(1));
    await userEvent.keyboard("m");
    await waitFor(() => expect(chip(row)!.className).toContain("ah-chip--fresh-fresh"));
    await actAsync(() => slow.resolve(null));
    await settle();
    expect(chip(rowEl("F1")!)!.className).toContain("ah-chip--fresh-fresh");
    await waitFor(() => expect(within(screen.getByRole("region", { name: "Properties" })).queryByText("never")).toBeNull());
  });
});

describe("FactList live", () => {
  it("a superseded row is replaced in place by its successor", async () => {
    renderScreen("/facts?project=DEMO", { LiveFactsQuery: () => liveAnswer([liveFact(2, { matches: false, supersededBy: 9, stale: true }), liveFact(9, { fact: { text: "Fact 9 text" } })], 3) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(rowIds()).toEqual(["F1", "F2", "F3"]);
    act(() => changeBus.emit(factEvent(1)));
    await waitFor(() => expect(rowIds()).toEqual(["F1", "F9", "F3"]), { timeout: 3000 });
    expect(rowEl("F9")!.textContent).toContain("Fact 9 text");
    expect(rowEl("F9")!.className).not.toContain("ah-row--out");
    await screen.findByText("3 of 3 facts · DemoSandbox");
  });

  it("a memory card's Facts view asks live under its card: a new fact of the project outside the card stays out", async () => {
    const cardOn = (v: Record<string, unknown>) => (v.filter as { card: string | null }).card === "C1";
    cardViews.set({});
    renderScreen(
      "/facts/card/C1?project=DEMO",
      {
        MemoryCardTabConflictsQuery: () => ({ data: { memoryConflicts: [] } }),
        // Card: F2 retired (1 left), F20 is the project's, not the card's. Project: F20 new, 3 of its own.
        LiveFactsQuery: (v) =>
          cardOn(v)
            ? liveAnswer([liveFact(20, { matches: false }), liveFact(2, { matches: false, fact: { freshness: "RETIRED", retireReason: "gone" } })], 1)
            : liveAnswer([liveFact(20), liveFact(2, { matches: false, fact: { freshness: "RETIRED", retireReason: "gone" } })], 3),
      },
      (v) => (cardOn(v) ? listAnswer([edge(1), edge(2)], 2) : listAnswer([edge(1), edge(2), edge(3)], 3)),
    );
    await screen.findByText("2 of 2 facts · DemoSandbox", {}, { timeout: 3000 });
    expect(hub.named("FactListQuery").at(-1)!.variables.filter).toMatchObject({ card: "C1" });
    // The list tab stays mounted behind the card tab: the card's grid is the last one.
    const cardGrid = () => screen.getAllByRole("grid").at(-1)!;
    const cardRows = () => [...cardGrid().querySelectorAll<HTMLElement>("tbody tr[data-row]")].map((r) => r.dataset.row);
    expect(cardRows()).toEqual(["F1", "F2"]);
    act(() => changeBus.emit(factEvent(1)));
    await screen.findByText("1 of 1 fact · DemoSandbox", {}, { timeout: 3000 });
    await settle();
    expect(cardRows()).toEqual(["F1", "F2"]);
    expect(cardGrid().querySelector<HTMLElement>('[data-row="F2"]')!.className).toContain("ah-row--out");
    expect(screen.queryByRole("button", { name: /new fact/ })).toBeNull();
    expect(
      hub
        .named("LiveFactsQuery")
        .map((c) => cardOn(c.variables))
        .sort(),
    ).toEqual([false, true]);
  });

  it("a live answer refreshes the row's conflict chip", async () => {
    renderScreen("/facts?project=DEMO", { LiveFactsQuery: () => liveAnswer([liveFact(2, { stale: true, fact: { freshness: "CHECK", staleReasons: ["x"], conflict: { id: "X1" } } })], 3) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    expect(within(rowEl("F2")!).queryByText("conflict")).toBeNull();
    act(() => changeBus.emit(factEvent(1)));
    await within(rowEl("F2")!).findByText("conflict", {}, { timeout: 3000 });
  });

  it("a change never moves a loaded row: a group the change reports does not take it to another head", async () => {
    const groupCounts = counts({
      total: 19,
      byGroup: [
        { group: "OWN", count: 2 },
        { group: "ORGANISATION", count: 4 },
        { group: "PERSONAL", count: 13 },
      ],
    });
    renderScreen(
      "/facts?project=OR",
      {
        LiveFactsQuery: () => ({
          data: {
            changedFacts: { untilSeq: 9, truncated: false, facts: [liveFact(1, { group: "ORGANISATION", fact: { text: "Fact 1 text, edited", project: orbit } })] },
            memoryCards: { totalCount: 0, items: [] },
            factCounts: groupCounts,
          },
        }),
      },
      () => ({
        data: {
          factCounts: groupCounts,
          facts: {
            edges: [edge(1, { project: orbit }), edge(2, { project: orbit }), edge(3, { orgName: "Orbit", work: true, project: null }, "ORGANISATION"), edge(4, { type: "USER", project: null }, "PERSONAL")],
            pageInfo: { endCursor: null, hasNextPage: false },
          },
        },
      }),
    );
    await screen.findByText("2 of 2 facts · 4 organisation · 13 personal shown here · Orbit API");
    const layout = () => [...document.querySelectorAll<HTMLElement>("tbody tr")].map((tr) => (tr.classList.contains("ah-table__group") ? `# ${tr.querySelector("th")!.childNodes[0]!.textContent}` : tr.dataset.row));
    const before = layout();
    expect(before).toEqual(["# Orbit API", "F1", "F2", "# Organisation: Orbit", "F3", "# Personal, shown here", "F4"]);
    act(() => changeBus.emit(factEvent(1)));
    await waitFor(() => expect(rowEl("F1")!.textContent).toContain("Fact 1 text, edited"), { timeout: 3000 });
    expect(layout()).toEqual(before);
  });

  it("a row that stops matching stays, dimmed, and leaves the shown count", async () => {
    renderScreen("/facts?project=DEMO", { LiveFactsQuery: () => liveAnswer([liveFact(3, { matches: false, fact: { freshness: "RETIRED", retireReason: "gone" } })], 2) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    act(() => changeBus.emit(factEvent(1)));
    await screen.findByText("2 of 2 facts · DemoSandbox", {}, { timeout: 3000 });
    expect(rowIds()).toEqual(["F1", "F2", "F3"]);
    expect(rowEl("F3")!.className).toContain("ah-row--out");
    expect(rowEl("F3")!.textContent).toContain("retired");
  });

  it("a new fact while the pointer is over the list waits behind 'N new'; a click reads page 1 again", async () => {
    let changed = false;
    renderScreen(
      "/facts?project=DEMO",
      { LiveFactsQuery: () => liveAnswer([liveFact(20, { stale: true, fact: { freshness: "CHECK", staleReasons: ["x"] } })], 4), FactListPaginationQuery: () => listAnswer([stale(20), stale(1), stale(2), edge(3)], 4) },
      () => (changed ? listAnswer([stale(20), stale(1), stale(2), edge(3)], 4) : listAnswer([stale(1), stale(2), edge(3)], 3, false, { stale: 2 })),
    );
    await screen.findByText("3 of 3 facts · DemoSandbox");
    await userEvent.hover(screen.getByRole("grid"));
    changed = true;
    act(() => changeBus.emit(factEvent(1)));
    const pill = await screen.findByRole("button", { name: "1 new fact: show it" }, { timeout: 3000 });
    expect(pill.textContent).toBe("1 new");
    expect(rowIds()).toEqual(["F1", "F2", "F3"]);
    await userEvent.click(pill);
    await waitFor(() => expect(rowIds()).toEqual(["F20", "F1", "F2", "F3"]));
    expect(screen.queryByRole("button", { name: /new fact/ })).toBeNull();
  });

  it("a truncated answer reads page 1 again", async () => {
    renderScreen("/facts?project=DEMO", { LiveFactsQuery: () => liveAnswer([], 3, true), FactListPaginationQuery: () => listAnswer([edge(7), edge(3)], 2) });
    await screen.findByText("3 of 3 facts · DemoSandbox");
    act(() => changeBus.emit(factEvent(1)));
    await waitFor(() => expect(rowIds()).toEqual(["F7", "F3"]), { timeout: 3000 });
    expect(hub.named("FactListPaginationQuery")).toHaveLength(1);
  });
});

describe("FactList after a lost hub", () => {
  it("a read the unreachable hub cut reads again once the hub answers, logging nothing", async () => {
    let down = true;
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      renderScreen("/facts?project=DEMO", { FactTreeQuery: () => treeAnswer }, () => {
        if (down) throw new TypeError("Failed to fetch");
        return listAnswer([stale(1), stale(2), edge(3)], 3, false, { stale: 2 });
      });
      await screen.findByText("The facts could not be read.");
      act(() => reachable.set(false));
      down = false;
      act(() => reachable.set(true));
      expect(await screen.findByText("3 of 3 facts · DemoSandbox")).toBeTruthy();
      expect(errors.mock.calls.filter(([first]) => first === "FactList")).toEqual([]);
    } finally {
      errors.mockRestore();
      reachable.set(true);
    }
  });
});

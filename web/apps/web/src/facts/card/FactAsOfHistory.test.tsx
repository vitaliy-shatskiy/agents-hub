import { actAsync } from "../../testing/actAsync";
// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { location$, navigate } from "../../routes";
import { saves, session, useStore } from "../../state";
import { fakeHub } from "../../tasks/fakeHub";
import { asOfFromSearch } from "../../ui/AsOfControl";
import { closeFactTab, factTabs } from "../tabs";
import { FactCard } from "./FactCard";

const sandbox = { key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true };
const at = "2026-10-03T12:20:00.000Z";

function factNow(over: Record<string, unknown> = {}) {
  return {
    __typename: "Fact",
    id: "id-F-311",
    rowId: 311,
    displayId: "F-311",
    type: "PROJECT",
    kind: null,
    text: "The hub listens on port 18961.",
    why: null,
    howToApply: null,
    orgName: "Personal",
    work: false,
    project: sandbox,
    validFrom: "2026-10-01T08:00:00Z",
    validTo: null,
    verifiedAt: "2026-10-05T08:00:00Z",
    freshness: "FRESH",
    staleReasons: [],
    needsCheck: false,
    checkId: "port-open",
    owner: "HUB",
    fileOwnedPath: null,
    revision: 7,
    retireReason: null,
    cards: [{ id: "C1", slug: "sandbox-notes", realPath: "C:/m/cs/sandbox-notes.md" }],
    cardCount: 1,
    chain: { older: [{ id: "id-F-299", displayId: "F-299", text: "The hub listens on port 18950." }], newer: [], capped: false },
    conflict: null,
    lastChange: { edges: [{ node: { seq: 7, op: "update", by: { at: "2026-10-05T08:00:00Z", agent: "owner", session: null, account: null, model: null }, changes: [] } }] },
    history: { totalCount: 1, edges: [{ node: { seq: 1, by: { at: "2026-10-01T08:00:00Z", agent: "owner" } } }] },
    ...over,
  };
}

const then = {
  seq: 3,
  at: "2026-10-02T10:00:00Z",
  revision: 3,
  type: "PROJECT",
  kind: null,
  text: "The hub listens on port 18960.",
  why: null,
  howToApply: null,
  validFrom: "2026-10-01T08:00:00Z",
  validTo: null,
  verifiedAt: "2026-10-02T08:00:00Z",
  freshness: "FRESH",
  staleReasons: [],
  retireReason: null,
};

const entry = (seq: number) => ({
  cursor: `c${seq}`,
  // The change log writes only "create" and "update": the kind is read from the changed fields.
  node: {
    seq,
    op: seq === 1 ? "create" : "update",
    by: { at: new Date(Date.UTC(2026, 9, 1, 8, seq)).toISOString(), agent: "owner", session: null, account: null, model: null, tokens: null },
    changes:
      seq === 1
        ? []
        : seq === 25
          ? [{ field: "validTo", from: null, to: "2026-10-01T11:00:00Z" }]
          : seq % 5 === 0
            ? [
                { field: "verifiedAt", from: "2026-10-01T08:00:00Z", to: "2026-10-01T09:00:00Z" },
                { field: "isStale", from: "true", to: "false" },
              ]
            : seq % 7 === 0
              ? [{ field: "checkedAt", from: null, to: "2026-10-01T10:00:00Z" }]
              : [{ field: "text", from: `v${seq - 1}`, to: `v${seq}` }],
  },
});
const page = (from: number, n: number, hasNextPage: boolean) => {
  const edges = Array.from({ length: n }, (_, i) => entry(from - i));
  return { totalCount: 25, edges, pageInfo: { hasNextPage, hasPreviousPage: false, startCursor: edges[0]?.cursor ?? null, endCursor: edges.at(-1)?.cursor ?? null } };
};

let hub: ReturnType<typeof fakeHub>;
let asOfAnswer: unknown;
beforeEach(() => {
  saves.clear();
  void saves.resume();
  session.set("signedIn");
  asOfAnswer = then;
  hub = fakeHub({
    FactCardQuery: () => ({ data: { fact: factNow() } }),
    FactCardToolbarQuery: () => ({ data: { fact: factNow() } }),
    FactAsOfCardQuery: () => ({ data: { fact: { ...factNow(), asOf: asOfAnswer } } }),
    FactHistoryTabQuery: () => ({ data: { fact: { ...factNow({ chain: { older: [], newer: [{ id: "id-F-412", displayId: "F-412", text: "x", validTo: null }], capped: false } }), history: page(25, 20, true) } } }),
    FactHistoryTabPaginationQuery: () => ({ data: { fact: { ...factNow(), history: page(5, 5, false) } } }),
    StaleSlotQuery: () => ({ data: { fact: { id: "id-F-311", sourceChanges: [] } } }),
  });
});
afterEach(() => {
  cleanup();
  saves.clear();
  session.set("unknown");
  navigate("/", true);
  for (const x of factTabs.get().open) closeFactTab(x.id);
});

function AtUrl() {
  const loc = useStore(location$);
  return <FactCard displayId="F-311" scope={{ project: "DEMO", org: null }} asOf={asOfFromSearch(loc.split("?")[1] ?? "")} />;
}

function showAt(moment: string | null) {
  navigate(`/facts/F-311?project=DEMO${moment ? `&asof=${moment}` : ""}`, true);
  return render(<AtUrl />, { wrapper: hub.wrapper });
}

describe("fact card: history and as of", () => {
  it("as-of is read-only", async () => {
    showAt(at);
    expect(await screen.findByText(/Viewing F-311 as of .* \(read-only\)/)).toBeTruthy();
    expect(screen.getByText("The hub listens on port 18960.")).toBeTruthy();
    expect(within(screen.getByRole("region", { name: "Text" })).getByText("changed since")).toBeTruthy();
    for (const key of ["e", "m", "c"]) fireEvent.keyDown(window, { key });
    await actAsync(() => undefined);
    expect(document.querySelector("textarea")).toBeNull();
    expect(screen.queryByRole("button", { name: /Mark verified/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /^Edit/ })).toBeNull();
    expect(hub.calls.filter((c) => /Mutation$/.test(c.name))).toEqual([]);
    expect(hub.named("FactCardQuery")).toEqual([]);
  });

  it("back to now restores the live card", async () => {
    showAt(at);
    await userEvent.click(await screen.findByRole("button", { name: "Back to now" }));
    expect(location$.get()).toBe("/facts/F-311?project=DEMO");
    expect(await screen.findByText("The hub listens on port 18961.", { selector: ".ah-prose p" })).toBeTruthy();
    expect(screen.queryByText(/read-only/)).toBeNull();
    expect(screen.getAllByRole("button", { name: /Mark verified/ }).length).toBeGreaterThan(0);
    act(() => navigate(`/facts/F-311?project=DEMO&asof=${at}`));
    await screen.findByText(/Viewing F-311 as of/);
    fireEvent.keyDown(window, { key: "Escape" });
    expect(location$.get()).toBe("/facts/F-311?project=DEMO");
  });

  it("history pages by 20 and says the count", async () => {
    showAt(null);
    await screen.findByText("The hub listens on port 18961.", { selector: ".ah-prose p" });
    await userEvent.click(screen.getByRole("tab", { name: "History" }));
    expect(await screen.findByText("20 of 25 versions")).toBeTruthy();
    const list = screen.getByRole("list", { name: "History of F-311" });
    expect(
      within(list)
        .getAllByRole("listitem")
        .filter((li) => li.classList.contains("ah-hist")),
    ).toHaveLength(20);
    expect(within(list).getAllByText("Marked verified").length).toBeGreaterThan(0);
    expect(within(list).getAllByText("Check ran").length).toBeGreaterThan(0);
    expect(within(list).getAllByText("Edited").length).toBeGreaterThan(0);
    expect(within(list).getByText("Superseded by F-412")).toBeTruthy();
    expect(within(list).queryByText("Retired")).toBeNull();
    expect(list.textContent).not.toMatch(/verifiedAt|checkedAt|isStale|\d{4}-\d{2}-\d{2}T/);
    expect(list.textContent).toContain(formatDateTime(new Date("2026-10-01T09:00:00Z")));
    await userEvent.click(screen.getByRole("button", { name: "Show more (5 left)" }));
    expect(await screen.findByText("25 of 25 versions")).toBeTruthy();
    expect(hub.named("FactHistoryTabPaginationQuery")[0]!.variables).toMatchObject({ count: 20, cursor: "c6", displayId: "F-311", scope: { project: "DEMO" } });
    await userEvent.click(within(list).getAllByRole("button", { name: "View as of this" })[0]!);
    await waitFor(() => expect(location$.get()).toContain("asof="));
    const asofOf = () => new URLSearchParams(location$.get().split("?")[1] ?? "").get("asof");
    const first = asofOf();
    await within(screen.getByRole("list", { name: "History of F-311" })).findByRole("button", { name: "Viewing this version" });
    const another = within(screen.getByRole("list", { name: "History of F-311" })).getAllByRole("button", { name: "View as of this" })[3]!;
    const anotherRow = another.closest("li")!;
    await userEvent.click(another);
    await waitFor(() => expect(asofOf()).not.toBe(first));
    await waitFor(() => expect(within(anotherRow).getByRole("button", { name: "Viewing this version" }).getAttribute("aria-pressed")).toBe("true"));
    expect(screen.getByText(/^Viewing F-311 as of/)).toBeTruthy();
    await userEvent.click(await within(screen.getByRole("list", { name: "History of F-311" })).findByRole("button", { name: "Viewing this version" }));
    await waitFor(() => expect(location$.get()).not.toContain("asof="));
  });

  it("the live card hidden under as-of takes no key", async () => {
    showAt(null);
    await screen.findByText("The hub listens on port 18961.", { selector: ".ah-prose p" });
    act(() => navigate(`/facts/F-311?project=DEMO&asof=${at}`));
    await screen.findByText(/Viewing F-311 as of/);
    for (const key of ["e", "m", "c"]) fireEvent.keyDown(window, { key });
    await actAsync(() => undefined);
    expect(saves.stillOpen()).toEqual([]);
    expect(hub.calls.filter((c) => /Mutation$/.test(c.name))).toEqual([]);
  });

  it("c runs the check on the live card", async () => {
    showAt(null);
    await screen.findByText("The hub listens on port 18961.", { selector: ".ah-prose p" });
    fireEvent.keyDown(window, { key: "c" });
    await waitFor(() => expect(hub.named("FactHeaderCheckMutation")).toHaveLength(1));
  });

  it("before creation links the predecessor", async () => {
    asOfAnswer = null;
    showAt("2026-09-01T10:00:00.000Z");
    expect(await screen.findByText("F-311 did not exist yet")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "F-299" }));
    expect(factTabs.get().active).toBe("F-299");
  });
});

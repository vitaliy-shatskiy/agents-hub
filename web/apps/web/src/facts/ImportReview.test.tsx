import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { createHash } from "node:crypto";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defaultFactsFilter } from "@agentshub/core/facts/filter";
import { session } from "../state";
import { deferred, fakeHub, type HubHandlers } from "../tasks/fakeHub";
import { ImportReview } from "./ImportReview";
import type { FactsPaneProps } from "./FactsScreen";
import { closeFactTab, directoriesTab, factTabs, importTab, openPlace } from "./tabs";

const json = (status: number, body: unknown = {}) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const credential = { toJSON: () => ({ id: "cred", type: "public-key" }) };

const fact = (n: number, text: string) => ({ id: Buffer.from(`Fact:F-${n}`).toString("base64"), rowId: n, displayId: `F-${n}`, type: "PROJECT", kind: null, text });
const factA = fact(3, "The hub listens on port 18960.");
const factB = fact(9, "Hub port is 18960.");
const factC = fact(14, "Tests run with pnpm test.");
const factD = fact(20, "Run the web tests with pnpm --dir web test.");
const mergeAB = { action: "merge-facts", subject: "F-3+F-9" };
const pairAB = { a: factA, b: factB, score: 0.93, merge: mergeAB };
const pairCD = { a: factC, b: factD, score: 0.88, merge: { action: "merge-facts", subject: "F-14+F-20" } };

const fileText = ["# Notes", "", "- The hub listens on port 18960.", "- Tests run with pnpm test.", "- A line the cut lost.", "", "end"].join("\n");
const fileBytes = Buffer.from(fileText, "utf8");

const review = (over: Record<string, unknown> = {}) => ({
  sourceLines: 37350,
  linesLanded: 37350,
  unresolvedCount: 2,
  unresolved: [
    { kind: "coverage", card: "C:/m/sandbox-notes.md", line: 5, detail: "1 lines the cut did not cover" },
    { kind: "unreadable", card: "C:/m/broken.md", line: null, detail: "access denied" },
  ],
  similarCount: 2,
  similar: [pairAB, pairCD],
  vectorsUsed: true,
  switched: 2,
  directories: 4,
  ...over,
});

let hub: ReturnType<typeof fakeHub>;
let reviewAnswers: unknown[];
let totalCards = 2;
let fetch: ReturnType<typeof vi.fn>;
let stepCalls: { path: string; body: Record<string, unknown> }[];
let prompt: { answer: () => Promise<void>; fn: ReturnType<typeof vi.fn> };

function makePrompt() {
  let answer: (v: unknown) => void = () => undefined;
  const fn = vi.fn(
    (o: { signal?: AbortSignal }) =>
      new Promise((resolve, reject) => {
        answer = resolve;
        o.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
      }),
  );
  return { fn, answer: () => actAsync(() => answer(credential)) };
}

const handlers = (): HubHandlers => ({
  ImportReviewQuery: () => ({ data: { importReview: reviewAnswers.length > 1 ? reviewAnswers.shift() : reviewAnswers[0] } }),
  ImportReviewKeepMutation: () => ({ data: { keepSimilarPair: true } }),
  MergeDialogMutation: () => ({ data: { mergeFacts: { id: factA.id, displayId: "F-3" } } }),
  ImportReviewCardsQuery: () => ({
    data: {
      memoryCards: {
        totalCount: totalCards,
        items: [
          { id: "C1", realPath: "C:/m/sandbox-notes.md" },
          { id: "C2", realPath: "C:/m/other.md" },
        ],
      },
    },
  }),
  ImportReviewFileQuery: () => ({
    data: {
      cardFile: {
        bytesBase64: fileBytes.toString("base64"),
        sha256: createHash("sha256").update(fileBytes).digest("hex"),
        tooLarge: false,
        missing: false,
        unreadable: null,
      },
    },
  }),
});

beforeEach(() => {
  reviewAnswers = [review()];
  totalCards = 2;
  hub = fakeHub(handlers());
  stepCalls = [];
  let grants = 0;
  fetch = vi.fn((path: string, init: RequestInit) => {
    stepCalls.push({ path, body: JSON.parse(init.body as string) as Record<string, unknown> });
    if (path === "/auth/stepup/options") return Promise.resolve(json(200, { challenge: "ch" }));
    if (path === "/auth/stepup/complete") return Promise.resolve(json(200, { grant: `g${++grants}` }));
    return Promise.resolve(json(404));
  });
  prompt = makePrompt();
  vi.stubGlobal("fetch", fetch);
  vi.stubGlobal("PublicKeyCredential", { parseRequestOptionsFromJSON: (o: unknown) => o });
  Object.defineProperty(navigator, "credentials", { configurable: true, value: { get: prompt.fn } });
});
afterEach(() => {
  refetchers.clear();
  session.set("unknown");
  vi.unstubAllGlobals();
  for (const x of factTabs.get().open) closeFactTab(x.id);
});

const refetchers = new Set<() => void>();
const live = {
  on: () => () => undefined,
  onRefetch: (fn: () => void) => {
    refetchers.add(fn);
    return () => void refetchers.delete(fn);
  },
};
function pane(): FactsPaneProps {
  return { url: { filter: defaultFactsFilter(null), selected: null, tab: null, view: null, asof: null }, filter: defaultFactsFilter(null), setUrl: () => undefined, scopeName: "Personal memory", active: true, live };
}
async function renderReview() {
  const p = pane();
  render(<ImportReview {...p} />, { wrapper: hub.wrapper });
  await screen.findByRole("progressbar");
}
const pairs = () => screen.getByRole("grid", { name: "Similar pairs", hidden: true });
const unresolved = () => screen.getByRole("grid", { name: "Unresolved items" });
const pairRow = (text: string) => within(pairs()).getByText(text).closest("tr") as HTMLElement;
const dialog = () => screen.getByRole("dialog");
const press = (name: string | RegExp, root: HTMLElement) => userEvent.click(within(root).getByRole("button", { name }));

describe("Import review", () => {
  it("coverage line with the two numbers", async () => {
    await renderReview();
    const bar = screen.getByRole("progressbar", { name: "37 350 of 37 350 source lines landed in a fact" });
    expect(bar.getAttribute("aria-valuenow")).toBe("100");
    expect(screen.getByText("2 of 4 directories switched")).toBeTruthy();
    expect(screen.getByRole("button", { name: /^Switch directories/ })).toBeTruthy();
  });

  it("counts in the slot heads say N of M over the cap", async () => {
    reviewAnswers = [review({ unresolvedCount: 120, similarCount: 2 })];
    await renderReview();
    expect(within(screen.getByRole("region", { name: "Unresolved items" })).getByText("2 of 120")).toBeTruthy();
    expect(within(screen.getByRole("region", { name: "Similar pairs" })).getByText("2")).toBeTruthy();
    expect(within(screen.getByRole("region", { name: "Similar pairs" })).queryByText(/ of /)).toBeNull();
  });

  it("Merge asks a passkey with the pair's target and cancel changes nothing", async () => {
    await renderReview();
    await press("Merge", pairRow(factB.text));
    expect(within(dialog()).getByText(factA.text)).toBeTruthy();
    expect(within(dialog()).getByText(factB.text)).toBeTruthy();
    await press(/^Merge with passkey/, dialog());
    await waitFor(() => expect(prompt.fn).toHaveBeenCalled());
    expect(stepCalls[0]).toEqual({ path: "/auth/stepup/options", body: mergeAB });
    expect(within(dialog()).getByText("Confirm in Windows Hello...")).toBeTruthy();
    await press(/^Cancel/, dialog());
    expect(await within(dialog()).findByText("Cancelled. Nothing changed.")).toBeTruthy();
    expect(stepCalls.map((c) => c.path)).toEqual(["/auth/stepup/options"]);
    expect(hub.named("MergeDialogMutation")).toHaveLength(0);
    expect(hub.named("ImportReviewKeepMutation")).toHaveLength(0);
    expect(within(pairs()).getByText(factB.text)).toBeTruthy();
    expect(hub.named("ImportReviewQuery")).toHaveLength(1);
  });

  it("a passkey that is accepted sends its grant with both facts, and the pair goes", async () => {
    reviewAnswers = [review(), review({ similarCount: 1, similar: [pairCD] })];
    await renderReview();
    await press("Merge", pairRow(factB.text));
    await press(/^Merge with passkey/, dialog());
    await waitFor(() => expect(prompt.fn).toHaveBeenCalled());
    await prompt.answer();
    await waitFor(() => expect(hub.named("MergeDialogMutation")).toHaveLength(1));
    expect(hub.named("MergeDialogMutation")[0]!.variables).toEqual({ a: factA.id, b: factB.id, grant: "g1" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(within(pairs()).queryByText(factB.text)).toBeNull());
    expect(within(pairs()).getByText(factD.text)).toBeTruthy();
  });

  it("Keep removes the pair without a passkey", async () => {
    reviewAnswers = [review(), review({ similarCount: 1, similar: [pairCD] })];
    await renderReview();
    await press("Keep", pairRow(factB.text));
    await waitFor(() => expect(hub.named("ImportReviewKeepMutation")).toHaveLength(1));
    expect(hub.named("ImportReviewKeepMutation")[0]!.variables).toEqual({ a: factA.id, b: factB.id });
    await waitFor(() => expect(within(pairs()).queryByText(factB.text)).toBeNull());
    expect(within(pairs()).getByText(factD.text)).toBeTruthy();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(fetch).not.toHaveBeenCalled();
    expect(prompt.fn).not.toHaveBeenCalled();
  });

  it("nothing imported shows the empty state with Import", async () => {
    reviewAnswers = [review({ sourceLines: 0, linesLanded: 0, unresolvedCount: 0, unresolved: [], similarCount: 0, similar: [], switched: 0, directories: 0 })];
    render(<ImportReview {...pane()} />, { wrapper: hub.wrapper });
    expect(await screen.findByText("Nothing is imported yet")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Import" })).toBeTruthy();
    expect(screen.queryByRole("progressbar")).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Import" }));
    expect(factTabs.get().active).toBe(directoriesTab);
  });

  it("Switch directories opens the tab and Esc comes back", async () => {
    openPlace(importTab);
    await renderReview();
    await userEvent.click(screen.getByRole("button", { name: /^Switch directories/ }));
    expect(factTabs.get().active).toBe(directoriesTab);
    fireEvent.keyDown(window, { key: "Escape" });
    expect(factTabs.get().active).toBe(importTab);
    openPlace(directoriesTab);
    fireEvent.keyDown(window, { key: "Escape" });
    expect(factTabs.get().active).toBe(directoriesTab);
  });

  it("an unresolved item shows the lines around it from its card file", async () => {
    await renderReview();
    await userEvent.click(within(unresolved()).getByText("C:/m/sandbox-notes.md"));
    const side = screen.getByRole("complementary", { name: "Details" });
    expect(await within(side).findByText("- A line the cut lost.")).toBeTruthy();
    expect(within(side).getByText("1 lines the cut did not cover")).toBeTruthy();
  });
  it("another scope shows none of the old scope's data, not even when its read fails", async () => {
    const gate = deferred<unknown>();
    hub = fakeHub({ ...handlers(), ImportReviewQuery: (v) => ((v.scope as { org?: string }).org ? gate.promise : { data: { importReview: review() } }) });
    const p = pane();
    const { rerender } = render(<ImportReview {...p} />, { wrapper: hub.wrapper });
    await screen.findByRole("progressbar");
    await userEvent.click(within(pairs()).getByText(factB.text));
    expect(screen.getAllByText(factB.text).length).toBeGreaterThan(1);
    rerender(<ImportReview {...p} filter={{ ...p.filter, scope: { project: null, org: "Work" } }} />);
    expect(screen.queryByText(factB.text)).toBeNull();
    expect(screen.queryByText("C:/m/sandbox-notes.md")).toBeNull();
    expect(screen.queryByRole("progressbar")).toBeNull();
    gate.resolve({ errors: [{ message: "no" }] });
    expect(await screen.findByText("The import review could not be read.")).toBeTruthy();
    expect(screen.queryByText(factB.text)).toBeNull();
    expect(screen.queryByText("Not updated: the hub did not answer. This is what was read before.")).toBeNull();
  });

  it("nothing landed but unreadable items listed is not the empty state", async () => {
    reviewAnswers = [
      review({
        sourceLines: 0,
        linesLanded: 0,
        unresolvedCount: 2,
        unresolved: [
          { kind: "unreadable", card: "C:/m/a.md", line: null, detail: "access denied" },
          { kind: "unreadable", card: "C:/m/b.md", line: null, detail: "locked" },
        ],
        similarCount: 0,
        similar: [],
        switched: 0,
        directories: 1,
      }),
    ];
    await renderReview();
    expect(screen.queryByText("Nothing is imported yet")).toBeNull();
    expect(within(unresolved()).getByText("C:/m/a.md")).toBeTruthy();
    expect(within(unresolved()).getByText("locked")).toBeTruthy();
  });

  it("the screen's refetch signal reads the review again", async () => {
    await renderReview();
    expect(hub.named("ImportReviewQuery")).toHaveLength(1);
    act(() => refetchers.forEach((f) => f()));
    await waitFor(() => expect(hub.named("ImportReviewQuery")).toHaveLength(2));
  });

  it("the card is matched without regard to case, and a missing card or line is said as it is", async () => {
    reviewAnswers = [
      review({
        unresolvedCount: 3,
        unresolved: [
          { kind: "coverage", card: "c:/M/Sandbox-Notes.md", line: 5, detail: "upper" },
          { kind: "coverage", card: "C:/m/past-the-cap.md", line: 2, detail: "far" },
          { kind: "unreadable", card: "C:/m/other.md", line: null, detail: "locked" },
        ],
      }),
    ];
    await renderReview();
    const side = () => screen.getByRole("complementary", { name: "Details" });
    await userEvent.click(within(unresolved()).getByText("upper"));
    expect(await within(side()).findByText("- A line the cut lost.")).toBeTruthy();
    await userEvent.click(within(unresolved()).getByText("far"));
    expect(await within(side()).findByText("This file is not one of the cards this scope sees.")).toBeTruthy();
    await userEvent.click(within(unresolved()).getByText("locked"));
    expect(await within(side()).findByText("The item names no line.")).toBeTruthy();
  });

  it("a card past the cap is said to be past the cap only when the scope has more than 500", async () => {
    totalCards = 600;
    reviewAnswers = [review({ unresolvedCount: 1, unresolved: [{ kind: "coverage", card: "C:/m/past-the-cap.md", line: 2, detail: "far" }] })];
    await renderReview();
    await userEvent.click(within(unresolved()).getByText("far"));
    expect(await within(screen.getByRole("complementary", { name: "Details" })).findByText("The card is not in the first 500 cards of this scope.")).toBeTruthy();
  });

  it("closing the dialog by a scope change ends the passkey ask and sends nothing", async () => {
    const p = pane();
    const { rerender } = render(<ImportReview {...p} />, { wrapper: hub.wrapper });
    await screen.findByRole("progressbar");
    await press("Merge", pairRow(factB.text));
    await press(/^Merge with passkey/, dialog());
    await waitFor(() => expect(prompt.fn).toHaveBeenCalled());
    const signal = (prompt.fn.mock.calls[0]![0] as { signal: AbortSignal }).signal;
    rerender(<ImportReview {...p} filter={{ ...p.filter, scope: { project: null, org: "Work" } }} />);
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(signal.aborted).toBe(true);
    await prompt.answer();
    await pastWindow(30);
    expect(stepCalls.map((c) => c.path)).toEqual(["/auth/stepup/options"]);
    expect(hub.named("MergeDialogMutation")).toHaveLength(0);
  });

  it("a Keep that fails after the scope changed writes no line into the new scope", async () => {
    const gate = deferred<unknown>();
    hub = fakeHub({ ...handlers(), ImportReviewKeepMutation: () => gate.promise });
    const p = pane();
    const { rerender } = render(<ImportReview {...p} />, { wrapper: hub.wrapper });
    await screen.findByRole("progressbar");
    await press("Keep", pairRow(factB.text));
    await waitFor(() => expect(hub.named("ImportReviewKeepMutation")).toHaveLength(1));
    rerender(<ImportReview {...p} filter={{ ...p.filter, scope: { project: null, org: "Work" } }} />);
    await screen.findByRole("progressbar");
    gate.resolve({ errors: [{ message: "denied" }] });
    await pastWindow(30);
    expect(screen.queryByText(/Keep failed/)).toBeNull();
  });

  it("a burst of refetch signals is one read running and one waiting; the newest answer is kept", async () => {
    const first = deferred<unknown>();
    let n = 0;
    hub = fakeHub({
      ...handlers(),
      ImportReviewQuery: () => (++n === 1 ? first.promise : { data: { importReview: review({ sourceLines: 200, linesLanded: 100 }) } }),
    });
    render(<ImportReview {...pane()} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(hub.named("ImportReviewQuery")).toHaveLength(1));
    act(() => {
      for (let i = 0; i < 3; i++) refetchers.forEach((f) => f());
    });
    expect(hub.named("ImportReviewQuery")).toHaveLength(1);
    first.resolve({ data: { importReview: review() } });
    expect(await screen.findByRole("progressbar", { name: "100 of 200 source lines landed in a fact" })).toBeTruthy();
    expect(hub.named("ImportReviewQuery")).toHaveLength(2);
  });

  it("a hidden tab reads nothing, and reads once when it is shown", async () => {
    const p = pane();
    const { rerender } = render(<ImportReview {...p} active={false} />, { wrapper: hub.wrapper });
    act(() => refetchers.forEach((f) => f()));
    await pastWindow(30);
    expect(hub.named("ImportReviewQuery")).toHaveLength(0);
    rerender(<ImportReview {...p} active />);
    await screen.findByRole("progressbar");
    expect(hub.named("ImportReviewQuery")).toHaveLength(1);
  });

  it("Esc back is not taken from a field, a modifier or a waiting sign-in", async () => {
    openPlace(importTab);
    await renderReview();
    const field = document.body.appendChild(document.createElement("input"));
    const toDirs = async () => {
      openPlace(importTab);
      await userEvent.click(screen.getByRole("button", { name: /^Switch directories/ }));
    };
    await toDirs();
    fireEvent.keyDown(field, { key: "Escape" });
    fireEvent.keyDown(window, { key: "Escape", ctrlKey: true });
    session.set("expired");
    fireEvent.keyDown(window, { key: "Escape" });
    expect(factTabs.get().active).toBe(directoriesTab);
    session.set("signedIn");
    fireEvent.keyDown(window, { key: "Escape" });
    expect(factTabs.get().active).toBe(importTab);
    field.remove();
  });

  it("a read again that shifts the rows keeps the pick and does not read its file again", async () => {
    const extra = { kind: "coverage", card: "C:/m/new-first.md", line: 1, detail: "a new first row" };
    const first = review();
    reviewAnswers = [first, review({ unresolvedCount: 3, unresolved: [extra, ...first.unresolved] })];
    await renderReview();
    await userEvent.click(within(unresolved()).getByText("C:/m/sandbox-notes.md"));
    const side = screen.getByRole("complementary", { name: "Details" });
    expect(await within(side).findByText("- A line the cut lost.")).toBeTruthy();
    act(() => refetchers.forEach((f) => f()));
    await within(unresolved()).findByText("a new first row");
    const picked = within(unresolved()).getByText("C:/m/sandbox-notes.md").closest("tr")!;
    expect(picked.getAttribute("aria-selected")).toBe("true");
    expect(within(side).getByText("- A line the cut lost.")).toBeTruthy();
    expect(hub.named("ImportReviewFileQuery")).toHaveLength(1);
  });
});

/** Flushes every pending answer and timer within `ms` on fake time, for a negative check. */
async function pastWindow(ms: number) {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
}

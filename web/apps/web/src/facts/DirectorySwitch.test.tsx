import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "@agentshub/core/i18n/t";
import { changeBus } from "../shell/changeBus";
import { toasts } from "../shell/toasts";
import { deferred } from "../tasks/fakeHub";
import { DirectorySwitch, followIdle } from "./DirectorySwitch";
import { checkAnswer, comparisonAnswer, dirNode, fakeDirHub, listAnswer, stepUpFetch } from "./dirs/fakeDirs";
import { dirRuns, stepsGrace } from "./dirs/switchRun";
import { factTabs, cardViews, listTab } from "./tabs";

let get: ReturnType<typeof vi.fn>;
let fetchMock: ReturnType<typeof vi.fn>;
beforeEach(() => {
  toasts.set([]);
  dirRuns.set({});
  factTabs.set({ open: [], active: listTab });
  cardViews.set({});
  fetchMock = vi.fn(stepUpFetch());
  get = vi.fn(() => Promise.resolve({ toJSON: () => ({ id: "c1", type: "public-key" }) }));
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("PublicKeyCredential", { parseRequestOptionsFromJSON: (o: unknown) => o });
  Object.defineProperty(navigator, "credentials", { configurable: true, value: { get } });
});
afterEach(() => {
  vi.unstubAllGlobals();
  followIdle.ms = 10_000;
  stepsGrace.ms = 5_000;
});

const row = (id: string) => document.querySelector<HTMLElement>(`[data-row="${id}"]`);
const cells = (id: string) => [...row(id)!.querySelectorAll("td")];
const primaries = () => [...document.querySelectorAll(".ah-table .ah-btn--primary")];
const button = (id: string, label: string) => within(row(id)!).queryByRole("button", { name: label });

const personal1 = dirNode("P1", { configOrder: 1 });
const personal2 = dirNode("P2", { configOrder: 2 });
const work1 = dirNode("W1", { orgName: "Acme", work: true, configOrder: 0 });

function mount(items: ReturnType<typeof dirNode>[], extra: Record<string, (v: Record<string, unknown>) => unknown> = {}) {
  const hub = fakeDirHub({
    DirectorySwitchQuery: () => listAnswer(items),
    useComparisonsQuery: () => comparisonAnswer(),
    SwitchDialogCheckMutation: () => checkAnswer(),
    ...extra,
  });
  const r = render(<DirectorySwitch />, { wrapper: hub.wrapper });
  return { ...r, hub };
}

describe("DirectorySwitch", () => {
  it("one primary, on the first ready personal row", async () => {
    // The work row comes first in config order; the personal row with the lower config order wins.
    mount([work1, personal2, personal1, dirNode("P0", { state: "NOT_IMPORTED", configOrder: 0 })]);
    // Comparisons come one at a time: the primary settles once every shadow row is compared.
    await waitFor(() => expect(row("P1")?.querySelector(".ah-btn--primary")).toBeTruthy());
    expect(primaries()).toHaveLength(1);
    expect(primaries()[0]!.textContent).toContain(t("facts.dirs.switch"));
    const groups = [...document.querySelectorAll(".ah-table__group")].map((g) => g.textContent);
    expect(groups[0]).toContain(t("facts.dirs.personal"));
    expect(groups[1]).toContain(t("facts.dirs.workGroup", { org: "Acme" }));
    expect(within(row("P1")!).getByText(t("facts.dirs.state.ready"))).toBeTruthy();
  });

  it("switch disabled while a file differs, with the sentence", async () => {
    mount([personal1], { useComparisonsQuery: () => comparisonAnswer({ identical: false, differing: 2, card: "CARD-7" }) });
    await waitFor(() => expect(within(row("P1")!).queryByText(t("facts.dirs.differsMany", { n: 2 }))).toBeTruthy());
    const sw = button("P1", t("facts.dirs.switch"))!;
    expect(sw.hasAttribute("disabled")).toBe(true);
    expect(sw.closest("[title]")!.getAttribute("title")).toBe(t("facts.dir.differsMany", { n: 2 }));
    expect(primaries()).toHaveLength(0);
    fireEvent.click(within(row("P1")!).getByText(t("facts.dirs.differsMany", { n: 2 })));
    expect(factTabs.get().active).toBe("card:CARD-7");
    expect(cardViews.get()["CARD-7"]).toBe("file");
  });

  it("one at a time while another switches", async () => {
    const { hub } = mount([dirNode("P1", { state: "SWITCHING", configOrder: 1 }), personal2]);
    await waitFor(() => expect(button("P2", t("facts.dirs.switch"))).toBeTruthy());
    await waitFor(() => expect(hub.named("useComparisonsQuery")).toHaveLength(1));
    const sw = button("P2", t("facts.dirs.switch"))!;
    expect(sw.hasAttribute("disabled")).toBe(true);
    expect(sw.closest("[title]")!.getAttribute("title")).toBe(t("facts.dir.oneAtATime", { name: "P1" }));
    expect(primaries()).toHaveLength(0);
    // A switch running since before page load: the first event is the current step.
    await waitFor(() => expect(hub.open("P1")).toHaveLength(1));
    act(() => hub.step("P1", 3, "flag"));
    expect(within(row("P1")!).getByText(t("facts.dirs.step", { step: 3, of: 4 }))).toBeTruthy();
    expect(cells("P1")[5]!.textContent).toBe(t("facts.dirs.dialog.step3"));
    act(() => hub.step("P1", 9, "a newer step"));
    expect(cells("P1")[5]!.textContent).toBe("a newer step");
  });

  it("a followed run with no final step ends when the directory reads no longer switching", async () => {
    followIdle.ms = 40;
    let reads = 0;
    const { hub } = mount([], {
      DirectorySwitchQuery: () => listAnswer([dirNode("P1", { state: ++reads === 1 ? "SWITCHING" : "SWITCHED" })]),
    });
    await waitFor(() => expect(hub.open("P1")).toHaveLength(1));
    await waitFor(() => expect(button("P1", t("facts.dirs.switchBack"))).toBeTruthy());
    expect(within(row("P1")!).getByText(t("facts.dirs.state.switched"))).toBeTruthy();
    // The follow ends in the effect cleanup, after the commit that drew the row.
    await waitFor(() => expect(hub.open("P1")).toHaveLength(0));
  });

  it("a switch that starts elsewhere while the dialog is open takes its primary away with the reason", async () => {
    let busy = false;
    const { hub } = mount([], {
      DirectorySwitchQuery: () => listAnswer([dirNode("P1", { configOrder: 1, state: busy ? "SWITCHING" : "SHADOW" }), personal2]),
    });
    await waitFor(() => expect(button("P2", t("facts.dirs.switch"))).toBeTruthy());
    fireEvent.click(button("P2", t("facts.dirs.switch"))!);
    await waitFor(() => expect(screen.getByRole("button", { name: t("facts.dirs.dialog.primarySwitch") }).hasAttribute("disabled")).toBe(false));
    busy = true;
    act(() => changeBus.emit({ seq: 5, truncated: false, entity: "memory-dir", entityId: 1, op: "update", at: null, agent: null, session: null }));
    await waitFor(() => expect(screen.queryByRole("button", { name: t("facts.dirs.dialog.primarySwitch") })).toBeNull());
    expect(screen.getByRole("dialog").textContent).toContain(t("facts.dir.oneAtATime", { name: "P1" }));
    expect(hub.named("DirectorySwitchQuery").length).toBeGreaterThan(1);
  });

  it("a state this client does not know offers no action", async () => {
    mount([personal1, dirNode("X1", { state: "FROZEN", configOrder: 3 })]);
    await waitFor(() => expect(row("X1")).toBeTruthy());
    expect(within(row("X1")!).getByText("frozen")).toBeTruthy();
    expect(within(row("X1")!).queryAllByRole("button")).toHaveLength(0);
  });

  it("no answer to the switch is not a refusal: it says the answer was lost and reads the row again", async () => {
    const { hub } = mount([personal1], { switchRunSwitchMutation: () => new Response("gateway", { status: 502 }) });
    await waitFor(() => expect(primaries()).toHaveLength(1));
    fireEvent.click(button("P1", t("facts.dirs.switch"))!);
    const primary = await screen.findByRole("button", { name: t("facts.dirs.dialog.primarySwitch") });
    await waitFor(() => expect(primary.hasAttribute("disabled")).toBe(false));
    const before = hub.named("DirectorySwitchQuery").length;
    fireEvent.click(primary);
    await waitFor(() => expect(toasts.get()).toHaveLength(1));
    expect(toasts.get()[0]).toMatchObject({ tone: "info", title: t("facts.dirs.toast.lost") });
    await waitFor(() => expect(hub.named("DirectorySwitchQuery").length).toBeGreaterThan(before));
  });

  it('the running row says "keep the originals in the hub" at step 2', async () => {
    const answer = deferred<unknown>();
    const { hub } = mount([personal1], { switchRunSwitchMutation: () => answer.promise });
    await waitFor(() => expect(primaries()).toHaveLength(1));
    fireEvent.click(button("P1", t("facts.dirs.switch"))!);
    const primary = await screen.findByRole("button", { name: t("facts.dirs.dialog.primarySwitch") });
    await waitFor(() => expect(primary.hasAttribute("disabled")).toBe(false));
    fireEvent.click(primary);
    await waitFor(() => expect(hub.named("switchRunSwitchMutation")).toHaveLength(1));
    expect(JSON.parse((fetchMock.mock.calls[0]![1] as RequestInit).body as string)).toEqual({ action: "switch-directory", subject: "key-of-P1" });
    expect(hub.named("switchRunSwitchMutation")[0]!.variables).toEqual({ id: "P1", grant: "g-1" });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(hub.open("P1")).toHaveLength(1);
    act(() => hub.step("P1", 1, "compare byte for byte"));
    act(() => hub.step("P1", 2, "keep the originals in the hub"));
    const [, , , , , compare, actions] = cells("P1");
    expect(compare!.textContent).toBe("keep the originals in the hub");
    expect(actions!.textContent).toBe(t("facts.dirs.step", { step: 2, of: 4 }));
    expect(within(row("P1")!).getByText(t("facts.dirs.state.switching"))).toBeTruthy();
    const before = hub.named("DirectorySwitchQuery").length;
    act(() => hub.step("P1", 4, "write the generated files", { done: true }));
    await actAsync(() => answer.resolve({ data: { switchDirectory: { id: "P1", state: "SWITCHED" } } }));
    await waitFor(() => expect(hub.named("DirectorySwitchQuery").length).toBeGreaterThan(before));
    expect(hub.open("P1")).toHaveLength(0);
  });

  it("an answer that lands before the last steps leaves them on the row until the steps end", async () => {
    // The answer comes over HTTP and the steps over the socket: steps 3 and 4 can arrive after the answer.
    const answer = deferred<unknown>();
    const { hub } = mount([personal1], { switchRunSwitchMutation: () => answer.promise });
    await waitFor(() => expect(primaries()).toHaveLength(1));
    fireEvent.click(button("P1", t("facts.dirs.switch"))!);
    const primary = await screen.findByRole("button", { name: t("facts.dirs.dialog.primarySwitch") });
    await waitFor(() => expect(primary.hasAttribute("disabled")).toBe(false));
    fireEvent.click(primary);
    await waitFor(() => expect(hub.open("P1")).toHaveLength(1));
    act(() => hub.step("P1", 2, "keep the originals in the hub"));
    await actAsync(() => answer.resolve({ data: { switchDirectory: { id: "P1", state: "SWITCHED" } } }));
    expect(hub.open("P1")).toHaveLength(1);
    act(() => hub.step("P1", 3, "mark the directory hub-owned"));
    expect(cells("P1")[6]!.textContent).toBe(t("facts.dirs.step", { step: 3, of: 4 }));
    act(() => hub.step("P1", 4, "write the generated files"));
    expect(cells("P1")[6]!.textContent).toBe(t("facts.dirs.step", { step: 4, of: 4 }));
    const before = hub.named("DirectorySwitchQuery").length;
    act(() => hub.step("P1", 4, "write the generated files", { done: true }));
    await waitFor(() => expect(hub.named("DirectorySwitchQuery").length).toBeGreaterThan(before));
    expect(hub.open("P1")).toHaveLength(0);
  });

  it("a running switch keeps the row at 44 px", async () => {
    // jsdom lays nothing out, so this pins what keeps the row at 44 px: a two-line table and no cell growing a third
    // line.
    const answer = deferred<unknown>();
    const { hub, container } = mount([personal1], { switchRunSwitchMutation: () => answer.promise });
    await waitFor(() => expect(primaries()).toHaveLength(1));
    const table = container.querySelector(".ah-table")!;
    expect(table.classList.contains("ah-table--two")).toBe(true);
    const heightBefore = row("P1")!.getBoundingClientRect().height;
    const countBefore = cells("P1").length;
    fireEvent.click(button("P1", t("facts.dirs.switch"))!);
    const primary = await screen.findByRole("button", { name: t("facts.dirs.dialog.primarySwitch") });
    await waitFor(() => expect(primary.hasAttribute("disabled")).toBe(false));
    fireEvent.click(primary);
    await waitFor(() => expect(hub.open("P1")).toHaveLength(1));
    act(() => hub.step("P1", 2, "keep the originals in the hub"));
    expect(row("P1")!.getBoundingClientRect().height).toBe(heightBefore);
    expect(cells("P1")).toHaveLength(countBefore);
    const [, , , , state, compare, actions] = cells("P1");
    expect(state!.querySelector(".ah-chip")).toBeTruthy();
    expect(state!.querySelector(".ah-progress--inline [role=progressbar]")).toBeTruthy();
    expect(state!.children).toHaveLength(1);
    expect(state!.firstElementChild!.children).toHaveLength(2);
    expect(compare!.querySelectorAll("*").length).toBeLessThanOrEqual(1);
    expect(actions!.querySelector("button")).toBeNull();
    // The steps end before the answer, so the run ends in this test, not inside a later one.
    act(() => hub.step("P1", 4, "write the generated files", { done: true }));
    await actAsync(() => answer.resolve({ data: { switchDirectory: { id: "P1", state: "SWITCHED" } } }));
    await waitFor(() => expect(dirRuns.get()).toEqual({}));
  });

  it("an answered switch whose steps never end lets them go after stepsGrace and reads the row again", async () => {
    stepsGrace.ms = 20;
    const answer = deferred<unknown>();
    const { hub } = mount([personal1], { switchRunSwitchMutation: () => answer.promise });
    await waitFor(() => expect(primaries()).toHaveLength(1));
    fireEvent.click(button("P1", t("facts.dirs.switch"))!);
    const primary = await screen.findByRole("button", { name: t("facts.dirs.dialog.primarySwitch") });
    await waitFor(() => expect(primary.hasAttribute("disabled")).toBe(false));
    fireEvent.click(primary);
    await waitFor(() => expect(hub.open("P1")).toHaveLength(1));
    act(() => hub.step("P1", 2, "keep the originals in the hub"));
    const before = hub.named("DirectorySwitchQuery").length;
    await actAsync(() => answer.resolve({ data: { switchDirectory: { id: "P1", state: "SWITCHED" } } }));
    await waitFor(() => expect(dirRuns.get()).toEqual({}));
    expect(hub.open("P1")).toHaveLength(0);
    await waitFor(() => expect(hub.named("DirectorySwitchQuery").length).toBeGreaterThan(before));
  });

  it("a refusal after the passkey shows the sentence and leaves the row", async () => {
    const sentence = "the round trip differs: notes.md";
    const { hub } = mount([personal1], { switchRunSwitchMutation: () => ({ data: null, errors: [{ message: sentence, extensions: { code: "REFUSED" } }] }) });
    await waitFor(() => expect(primaries()).toHaveLength(1));
    fireEvent.click(button("P1", t("facts.dirs.switch"))!);
    const primary = await screen.findByRole("button", { name: t("facts.dirs.dialog.primarySwitch") });
    await waitFor(() => expect(primary.hasAttribute("disabled")).toBe(false));
    fireEvent.click(primary);
    await waitFor(() => expect(toasts.get()).toHaveLength(1));
    expect(toasts.get()[0]).toMatchObject({ tone: "error", title: t("facts.dirs.toast.switchFailed"), text: sentence });
    await waitFor(() => expect(button("P1", t("facts.dirs.switch"))).toBeTruthy());
    expect(within(row("P1")!).getByText(t("facts.dirs.state.ready"))).toBeTruthy();
    expect(dirRuns.get()).toEqual({});
    expect(hub.open("P1")).toHaveLength(0);
  });

  it("comparisons run one at a time, top first", async () => {
    const answers: Record<string, ReturnType<typeof deferred<unknown>>> = {};
    const { hub } = mount([work1, personal2, personal1, dirNode("S1", { state: "SWITCHED", configOrder: 3 })], {
      useComparisonsQuery: (v) => (answers[String(v.id)] = deferred<unknown>()).promise,
    });
    // The table loads without the comparisons (D151); the top row is asked first.
    await waitFor(() => expect(hub.named("useComparisonsQuery")).toHaveLength(1));
    expect(hub.named("useComparisonsQuery")[0]!.variables).toEqual({ id: "P2" });
    expect(within(row("P2")!).getByText(t("facts.dirs.comparing"))).toBeTruthy();
    const fact = (seq: number) => changeBus.emit({ seq, truncated: false, entity: "fact", entityId: 1, op: "update", at: null, agent: null, session: null });
    act(() => fact(8));
    await pastWindow(20);
    expect(hub.named("useComparisonsQuery")).toHaveLength(1);
    await actAsync(() => answers.P2!.resolve(comparisonAnswer({ identical: false, differing: 5 })));
    await waitFor(() => expect(hub.named("useComparisonsQuery")).toHaveLength(2));
    expect(hub.named("useComparisonsQuery")[1]!.variables).toEqual({ id: "P2" });
    expect(within(row("P2")!).queryByText(t("facts.dirs.differsMany", { n: 5 }))).toBeNull();
    await actAsync(() => answers.P2!.resolve(comparisonAnswer()));
    await waitFor(() => expect(hub.named("useComparisonsQuery")).toHaveLength(3));
    expect(hub.named("useComparisonsQuery")[2]!.variables).toEqual({ id: "P1" });
    await actAsync(() => answers.P1!.resolve(comparisonAnswer()));
    await waitFor(() => expect(hub.named("useComparisonsQuery")).toHaveLength(4));
    expect(hub.named("useComparisonsQuery")[3]!.variables).toEqual({ id: "W1" });
    await actAsync(() => answers.W1!.resolve(comparisonAnswer()));
    await pastWindow(20);
    expect(hub.named("useComparisonsQuery")).toHaveLength(4);
    act(() => fact(9));
    await waitFor(() => expect(hub.named("useComparisonsQuery")).toHaveLength(5));
    expect(hub.named("useComparisonsQuery")[4]!.variables).toEqual({ id: "P2" });
  });

  it("a not imported row offers Import only; nothing imported is an empty state with Import", async () => {
    mount([dirNode("P0", { state: "NOT_IMPORTED" }), dirNode("P9", { state: "NOT_IMPORTED", configOrder: 1 })]);
    const empty = await screen.findByText(t("facts.dirs.empty"));
    expect(empty).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: t("facts.dirs.import") }));
    expect(await screen.findByRole("button", { name: t("facts.dirs.dialog.primaryImport") })).toBeTruthy();
    expect(screen.getByRole("dialog").textContent).toContain("C:\\memory\\P0");
  });

  it("a not imported row in the table has no Switch and no Switch back", async () => {
    mount([personal1, dirNode("P0", { state: "NOT_IMPORTED", configOrder: 0 })]);
    await waitFor(() => expect(row("P0")).toBeTruthy());
    expect(button("P0", t("facts.dirs.import"))).toBeTruthy();
    expect(button("P0", t("facts.dirs.switch"))).toBeNull();
    expect(button("P0", t("facts.dirs.switchBack"))).toBeNull();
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

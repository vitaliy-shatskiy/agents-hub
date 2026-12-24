import { actAsync } from "../../testing/actAsync";
// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { location$, navigate } from "../../routes";
import { changeBus } from "../../shell/changeBus";
import { projectList } from "../../shell/ProjectSwitcher";
import { readOnlySession, setReadOnly } from "../../shell/readOnly";
import { toasts } from "../../shell/toasts";
import { saves, session } from "../../state";
import { fieldEdits } from "../../tasks/card/fieldEdits";
import { fakeHub } from "../../tasks/fakeHub";
import { cardViews, closeFactTab, factTabs, openFact } from "../tabs";
import { FactCard } from "./FactCard";

const sandbox = { key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true };
const t0 = "2026-10-09T10:05:00Z";

/** A fact's wording never changes in place: a new wording supersedes it and closes it out, as
 * MemoryService.UpdateFactAsync does. */
interface Stored {
  id: string;
  text: string;
  why: string | null;
  how: string | null;
  type: string;
  revision: number;
  validTo: string | null;
  older: string[];
  newer: string[];
  last: { op: string; agent: string; session: string | null; changes: { field: string; from: string | null; to: string | null }[] };
  owner: "HUB" | "FILE" | "NONE";
  work: boolean;
  project: typeof sandbox | null;
  freshness: "FRESH" | "CHECK" | "RETIRED";
  verifiedAt: string | null;
  checkId: string | null;
  conflict: Record<string, unknown> | null;
}

let facts: Record<string, Stored>;
let next: number;
const f311 = (): Stored => ({
  id: "F-311",
  text: "The hub listens on port 18960.",
  why: null,
  how: null,
  type: "PROJECT",
  revision: 4,
  validTo: null,
  older: [],
  newer: [],
  last: { op: "create", agent: "owner", session: null, changes: [] },
  owner: "HUB",
  work: false,
  project: sandbox,
  freshness: "FRESH",
  verifiedAt: "2026-10-02T08:00:00Z",
  checkId: null,
  conflict: null,
});

const cards = [
  { id: "C1", slug: "sandbox-notes", realPath: "C:/m/cs/sandbox-notes.md" },
  { id: "C2", slug: "hub-ports", realPath: "C:/m/cs/hub-ports.md" },
];

function factNode(displayId = "F-311") {
  const s = facts[displayId]!;
  const brief = (id: string) => ({ id: `id-${id}`, displayId: id, text: facts[id]!.text });
  return {
    __typename: "Fact",
    id: `id-${displayId}`,
    rowId: Number(displayId.slice(2)),
    displayId,
    type: s.type,
    kind: null,
    text: s.text,
    why: s.why,
    howToApply: s.how,
    orgName: s.work ? "Orbit" : "Personal",
    work: s.work,
    project: s.project,
    validFrom: "2026-10-01T08:00:00Z",
    validTo: s.validTo,
    verifiedAt: s.verifiedAt,
    freshness: s.freshness,
    staleReasons: s.freshness === "CHECK" ? ["deploy/hub.json changed in 3f2a1c0"] : [],
    needsCheck: false,
    checkId: s.checkId,
    owner: s.owner,
    fileOwnedPath: s.owner === "FILE" ? "C:/m/cs/sandbox-notes.md" : null,
    revision: s.revision,
    retireReason: null,
    cards,
    cardCount: 2,
    chain: { older: s.older.map(brief), newer: s.newer.map(brief), capped: false },
    conflict: s.conflict,
    lastChange: { edges: [{ node: { seq: s.revision, op: s.last.op, by: { at: t0, agent: s.last.agent, session: s.last.session, account: null, model: null }, changes: s.last.changes } }] },
    history: { totalCount: 1, edges: [{ node: { seq: 1, by: { at: "2026-10-01T08:00:00Z", agent: "owner" } } }] },
  };
}

const liveOf = (id: string): string => (facts[id]!.newer.length ? liveOf(facts[id]!.newer.at(-1)!) : id);

const conflictError = (id: string) => {
  const live = liveOf(id);
  return { errors: [{ message: `${id} changed since revision`, extensions: { code: "CONFLICT", ...(live !== id ? { successor: live } : {}) } }] };
};

function supersede(id: string, words: Partial<Pick<Stored, "text" | "why" | "how">>, who: { agent: string; session: string | null }): string {
  const old = facts[id]!;
  const nid = `F-${next++}`;
  facts[nid] = { ...old, ...words, id: nid, revision: 1, validTo: null, older: [...old.older, id], newer: [], last: { op: "create", ...who, changes: [] } };
  facts[id] = { ...old, validTo: t0, newer: [nid], last: { op: "update", ...who, changes: [{ field: "validTo", from: null, to: t0 }] } };
  for (const o of old.older) facts[o] = { ...facts[o]!, newer: [...facts[o]!.newer, nid] };
  return nid;
}

const idOf = (v: Record<string, unknown>) => String(v.id).replace(/^id-/, "");

/** As the hub does: a stale revision is CONFLICT with the live successor, a wording change makes a new fact, a
 * closed-out fact is refused. */
function update(v: Record<string, unknown>) {
  const id = idOf(v);
  const s = facts[id]!;
  if (v.revision !== s.revision || s.validTo) return conflictError(id);
  const patch = v.patch as { text?: string; why?: string; howToApply?: string };
  const words = { text: patch.text ?? s.text, why: patch.why === undefined ? s.why : patch.why || null, how: patch.howToApply === undefined ? s.how : patch.howToApply || null };
  if (words.text === s.text && words.why === s.why && words.how === s.how) return { data: { updateFact: { fact: factNode(id), superseded: null } } };
  const nid = supersede(id, words, { agent: "owner", session: "site:aa" });
  return { data: { updateFact: { fact: factNode(nid), superseded: factNode(id) } } };
}

function agentRewords(words: Partial<Pick<Stored, "text" | "why" | "how">>, emit = true): string {
  const nid = supersede("F-311", words, { agent: "claude", session: "s-42" });
  if (emit) act(() => changeBus.emit({ seq: 100, truncated: false, entity: "fact", entityId: 311, op: "update", at: t0, agent: "claude", session: "s-42" }));
  return nid;
}

function checkRun() {
  const s = facts["F-311"]!;
  facts["F-311"] = { ...s, revision: s.revision + 1, last: { op: "update", agent: "run-checks", session: null, changes: [{ field: "checkedAt", from: null, to: t0 }] } };
}

let hub: ReturnType<typeof fakeHub>;
let retire: (v: Record<string, unknown>) => unknown;
let verify: () => unknown;
beforeEach(() => {
  facts = { "F-311": f311() };
  next = 412;
  saves.clear();
  void saves.resume();
  session.set("signedIn");
  fieldEdits.reset();
  toasts.set([]);
  projectList.set(null);
  retire = (v) => {
    const id = idOf(v);
    if (v.revision !== facts[id]!.revision || facts[id]!.validTo) return conflictError(id);
    facts[id] = { ...facts[id]!, validTo: t0, freshness: "RETIRED", revision: facts[id]!.revision + 1 };
    return { data: { retireFact: { leftCards: ["sandbox-notes", "hub-ports"], fact: factNode(id) } } };
  };
  verify = () => {
    facts["F-311"] = { ...facts["F-311"]!, verifiedAt: t0, freshness: "FRESH", revision: facts["F-311"]!.revision + 1 };
    return { data: { markFactVerified: { ...factNode(), freshness: "FRESH" } } };
  };
  hub = fakeHub({
    FactCardQuery: (v) => ({ data: { fact: facts[String(v.displayId)] ? factNode(String(v.displayId)) : null } }),
    FactCardToolbarQuery: (v) => ({ data: { fact: factNode(String(v.displayId)) } }),
    useFactEditFactQuery: (v) => ({ data: { fact: factNode(String(v.displayId)) } }),
    useFactEditUpdateMutation: update,
    FactHeaderVerifyMutation: () => verify(),
    RetireDialogMutation: (v) => retire(v),
    FactConflictDialogMutation: () => ({ data: { resolveConflict: { notWritten: [], fact: factNode() } } }),
    StaleSlotQuery: () => ({ data: { fact: { id: "id-F-311", sourceChanges: [] } } }),
  });
});
afterEach(() => {
  cleanup();
  saves.clear();
  session.set("unknown");
  navigate("/", true);
  for (const x of factTabs.get().open) closeFactTab(x.id);
  cardViews.set({});
});

const textSlot = () => screen.getByRole("region", { name: "Text" });
const textBox = () => within(textSlot()).getByLabelText<HTMLTextAreaElement>("Text");
const updates = () => hub.named("useFactEditUpdateMutation").map((c) => c.variables);
const toastTexts = () => toasts.get().map((x) => x.text);
const headerButton = (name: RegExp) => screen.getAllByRole("button", { name }).find((x) => x.closest("header"))! as HTMLButtonElement;

async function show(scope: { project: string | null; org: string | null } = { project: "DEMO", org: null }) {
  const view = render(<FactCard displayId="F-311" scope={scope} asOf={null} />, { wrapper: hub.wrapper });
  await screen.findByText(facts["F-311"]!.text, { selector: ".ah-prose p" });
  return view;
}

async function openEditor(text: string) {
  await show();
  await userEvent.click(within(textSlot()).getByRole("button", { name: /Edit/ }));
  fireEvent.change(textBox(), { target: { value: text } });
}

describe("FactCard", () => {
  it("a live rewording names the successor and its wording at once, the draft kept", async () => {
    await openEditor("mine");
    agentRewords({ text: "The hub listens on port 18970." });
    const banner = (await screen.findByText("Reworded by claude as F-412")).closest(".ah-banner") as HTMLElement;
    expect(within(banner).getByText("The hub listens on port 18970.")).toBeTruthy();
    expect(textBox().value).toBe("mine");
    expect(updates()).toEqual([]);
  });

  it("an in-place change (the importer's edge case) keeps both texts until Apply", async () => {
    await openEditor("mine");
    facts["F-311"] = { ...facts["F-311"]!, text: "theirs", revision: 5, last: { op: "update", agent: "claude", session: "s-42", changes: [{ field: "text", from: "x", to: "theirs" }] } };
    act(() => changeBus.emit({ seq: 5, truncated: false, entity: "fact", entityId: 311, op: "update", at: t0, agent: "claude", session: "s-42" }));
    expect(await screen.findByText("Changed by claude in s-42 while you were editing")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("mine")).toBeTruthy();
    expect(within(dialog).getByText("theirs")).toBeTruthy();
    await userEvent.click(within(dialog).getByRole("radio", { name: "Keep mine" }));
    expect(updates()).toEqual([]);
    await userEvent.click(within(dialog).getByRole("button", { name: /Apply/ }));
    await waitFor(() => expect(updates()).toHaveLength(1));
    expect(updates()[0]).toMatchObject({ id: "id-F-311", revision: 5, patch: { text: "mine" }, scope: { project: "DEMO" } });
  });

  it("save after supersede follows the new id", async () => {
    openFact("F-311", true);
    await openEditor("The hub listens on port 18961.");
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Save/ }));
    await waitFor(() => expect(factTabs.get()).toEqual({ open: [{ id: "F-412", preview: false }], active: "F-412" }));
    expect(toastTexts()).toContain("F-311 superseded by F-412");
    expect(updates()[0]).toEqual({ id: "id-F-311", revision: 4, patch: { text: "The hub listens on port 18961." }, scope: { project: "DEMO" } });
  });

  it("supersede is the dialog form of Edit: the tab follows the new id", async () => {
    hub = fakeHub({
      FactCardQuery: (v) => ({ data: { fact: factNode(String(v.displayId)) } }),
      FactCardToolbarQuery: (v) => ({ data: { fact: factNode(String(v.displayId)) } }),
      SupersedeDialogMutation: (v) => {
        const nid = supersede("F-311", { text: String(v.text) }, { agent: "owner", session: "site:aa" });
        return { data: { supersedeFact: { fact: factNode(nid), superseded: factNode() } } };
      },
    });
    openFact("F-311", true);
    await show();
    await userEvent.click(headerButton(/^Supersede/));
    const dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText("New wording"), { target: { value: "The hub listens on 18961." } });
    await userEvent.click(within(dialog).getByRole("button", { name: /^Supersede/ }));
    await waitFor(() => expect(factTabs.get().active).toBe("F-412"));
    expect(toastTexts()).toContain("F-311 superseded by F-412");
    expect(hub.named("SupersedeDialogMutation")[0]!.variables).toMatchObject({ id: "id-F-311", revision: 4, text: "The hub listens on 18961.", scope: { project: "DEMO" } });
  });

  it("reworded meanwhile names the successor", async () => {
    openFact("F-311", true);
    await openEditor("my wording");
    agentRewords({ text: "The hub listens on port 18970." }, false);
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Save/ }));
    const banner = (await screen.findByText("Reworded by claude as F-412")).closest(".ah-banner") as HTMLElement;
    expect(within(banner).getByText("The hub listens on port 18970.")).toBeTruthy();
    expect(updates()).toHaveLength(1);
    expect(textBox().value).toBe("my wording");
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    expect(factTabs.get().open.map((x) => x.id)).toEqual(["F-311", "F-412"]);
  });

  it("keep mine onto a successor sends only the fields the owner changed and lands on the new fact", async () => {
    facts["F-311"] = { ...facts["F-311"]!, type: "FEEDBACK", why: "old why" };
    openFact("F-311", true);
    await show();
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Edit/ }));
    fireEvent.change(within(textSlot()).getByLabelText("Why"), { target: { value: "my why" } });
    agentRewords({ text: "The hub listens on port 18970." });
    expect(await screen.findByText("Reworded by claude as F-412")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Keep mine" }));
    await waitFor(() => expect(updates()).toHaveLength(1));
    expect(updates()[0]).toEqual({ id: "id-F-412", revision: 1, patch: { why: "my why" }, scope: { project: "DEMO" } });
    expect(facts["F-413"]).toMatchObject({ text: "The hub listens on port 18970.", why: "my why" });
    await waitFor(() => expect(factTabs.get()).toEqual({ open: [{ id: "F-413", preview: false }], active: "F-413" }));
  });

  it("file-owned: E does nothing, actions disabled with the sentence, Mark verified works", async () => {
    facts["F-311"]!.owner = "FILE";
    await show();
    const sentence = "This directory is still file-owned. Edit C:/m/cs/sandbox-notes.md.";
    expect(screen.getByText("This directory is still file-owned.")).toBeTruthy();
    expect(screen.getByText("C:/m/cs/sandbox-notes.md", { selector: "code" })).toBeTruthy();
    fireEvent.keyDown(window, { key: "e" });
    expect(screen.queryByRole("textbox", { name: "Text" })).toBeNull();
    expect(saves.stillOpen()).toEqual([]);
    expect(within(textSlot()).queryByRole("button", { name: /Edit/ })).toBeNull();
    for (const name of [/^Edit/, /^Supersede/, /^Retire/]) {
      const b = headerButton(name);
      expect(b.disabled).toBe(true);
      expect(b.parentElement!.getAttribute("title")).toBe(sentence);
    }
    fireEvent.keyDown(window, { key: "m" });
    await waitFor(() => expect(hub.named("FactHeaderVerifyMutation")).toHaveLength(1));
    expect(hub.named("FactHeaderVerifyMutation")[0]!.variables).toEqual({ id: "id-F-311" });
    expect(toastTexts()).toContain("F-311 marked verified.");
    await userEvent.click(screen.getByRole("button", { name: "Open the file" }));
    expect(cardViews.get()).toEqual({ C1: "file" });
    expect(factTabs.get().active).toBe("card:C1");
  });

  it("personal in a work project has no editors and opens its home", async () => {
    projectList.set({ items: [{ id: "P-ORB", key: "ORB", name: "Orbit API", colourSlot: 2, work: true, confirmed: true }] } as never);
    facts["F-311"]!.type = "FEEDBACK";
    await show({ project: "ORB", org: null });
    expect(screen.getByText("Personal fact of the card sandbox-notes, shown here: it is read-only in this project.")).toBeTruthy();
    expect(within(textSlot()).queryByRole("button", { name: /Edit/ })).toBeNull();
    fireEvent.keyDown(window, { key: "e" });
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(saves.stillOpen()).toEqual([]);
    await userEvent.click(screen.getByRole("button", { name: "Open in DemoSandbox" }));
    expect(location$.get()).toBe("/facts/F-311?project=DEMO");
  });

  it("four lines refuse Save with the sentence", async () => {
    await openEditor("one\ntwo");
    expect(within(textSlot()).getByText("2 of 3 lines")).toBeTruthy();
    fireEvent.change(textBox(), { target: { value: "one\ntwo\nthree\nfour" } });
    expect(within(textSlot()).getByText("A fact is 1-3 lines: split it into several facts")).toBeTruthy();
    expect(within(textSlot()).getByRole<HTMLButtonElement>("button", { name: /Save/ }).disabled).toBe(true);
    fireEvent.keyDown(textBox(), { key: "Enter", ctrlKey: true });
    await actAsync(() => undefined);
    expect(updates()).toEqual([]);
  });

  it("retire names the cards it leaves", async () => {
    await show();
    await userEvent.click(headerButton(/^Retire/));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("It leaves these cards:")).toBeTruthy();
    expect(within(dialog).getByText("sandbox-notes")).toBeTruthy();
    expect(within(dialog).getByText("hub-ports")).toBeTruthy();
    expect(document.activeElement?.textContent).toContain("Cancel");
    fireEvent.change(within(dialog).getByLabelText("Reason (optional)"), { target: { value: "port moved" } });
    await userEvent.click(within(dialog).getByRole("button", { name: /^Retire/ }));
    await waitFor(() => expect(toastTexts()).toContain("F-311 retired; it left 2 cards"));
    expect(hub.named("RetireDialogMutation").map((c) => c.variables)).toEqual([{ id: "id-F-311", revision: 4, reason: "port moved", scope: { project: "DEMO" } }]);
  });

  it("retire after a check run resends once", async () => {
    await show();
    checkRun();
    await userEvent.click(headerButton(/^Retire/));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: /^Retire/ }));
    await waitFor(() => expect(toastTexts()).toContain("F-311 retired; it left 2 cards"));
    expect(hub.named("RetireDialogMutation").map((c) => c.variables.revision)).toEqual([4, 5]);
  });

  it("retire of a reworded fact resends nothing and names the successor", async () => {
    await show();
    agentRewords({ text: "The hub listens on port 18970." }, false);
    await userEvent.click(headerButton(/^Retire/));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: /^Retire/ }));
    expect(await screen.findByText("Reworded by claude as F-412 - review it before retiring")).toBeTruthy();
    expect(hub.named("RetireDialogMutation")).toHaveLength(1);
    expect(toastTexts().some((x) => x.includes("retired"))).toBe(false);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("retire checks the live fact first: reworded while the dialog was open, nothing is sent", async () => {
    await show();
    await userEvent.click(headerButton(/^Retire/));
    const dialog = await screen.findByRole("dialog");
    agentRewords({ text: "The hub listens on port 18970." });
    await waitFor(() => expect(hub.named("FactCardQuery").length).toBeGreaterThan(1));
    await actAsync(() => undefined);
    await userEvent.click(within(dialog).getByRole("button", { name: /^Retire/ }));
    expect(await screen.findByText("Reworded by claude as F-412 - review it before retiring")).toBeTruthy();
    expect(hub.named("RetireDialogMutation")).toEqual([]);
    expect(toastTexts()).toEqual([]);
  });

  it("Review sends a field picked as mine even when the owner did not edit it", async () => {
    facts["F-311"] = { ...facts["F-311"]!, type: "FEEDBACK", why: "old why" };
    await show();
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Edit/ }));
    fireEvent.change(within(textSlot()).getByLabelText("Why"), { target: { value: "my why" } });
    // The importer's edge case: Text and Why change in place under the open editor.
    facts["F-311"] = { ...facts["F-311"], text: "theirs", why: "their why", revision: 5, last: { op: "update", agent: "claude", session: "s-42", changes: [{ field: "text", from: "x", to: "theirs" }] } };
    act(() => changeBus.emit({ seq: 5, truncated: false, entity: "fact", entityId: 311, op: "update", at: t0, agent: "claude", session: "s-42" }));
    await screen.findByText("Changed by claude in s-42 while you were editing");
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    for (const field of ["Text", "Why"]) await userEvent.click(within(within(dialog).getByRole("region", { name: field })).getByRole("radio", { name: "Keep mine" }));
    await userEvent.click(within(dialog).getByRole("button", { name: /Apply/ }));
    await waitFor(() => expect(updates()).toHaveLength(1));
    expect(updates()[0]).toEqual({ id: "id-F-311", revision: 5, patch: { text: "The hub listens on port 18960.", why: "my why" }, scope: { project: "DEMO" } });
  });

  it("keep mine after a save's CONFLICT reopen sends only the owner's fields onto the successor", async () => {
    facts["F-311"] = { ...facts["F-311"]!, type: "FEEDBACK", why: "old why" };
    openFact("F-311", true);
    await show();
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Edit/ }));
    fireEvent.change(within(textSlot()).getByLabelText("Why"), { target: { value: "my why" } });
    agentRewords({ text: "The hub listens on port 18970." }, false);
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Save/ }));
    await screen.findByText("Reworded by claude as F-412");
    await userEvent.click(screen.getByRole("button", { name: "Keep mine" }));
    await waitFor(() => expect(updates()).toHaveLength(2));
    expect(updates()[1]).toEqual({ id: "id-F-412", revision: 1, patch: { why: "my why" }, scope: { project: "DEMO" } });
    await waitFor(() => expect(factTabs.get().active).toBe("F-413"));
    expect(toastTexts()).toContain("F-412 superseded by F-413");
  });

  it("retire meeting a second CONFLICT is an error, never a third send", async () => {
    retire = (v) => conflictError(idOf(v));
    await show();
    checkRun();
    await userEvent.click(headerButton(/^Retire/));
    const dialog = await screen.findByRole("dialog");
    await userEvent.click(within(dialog).getByRole("button", { name: /^Retire/ }));
    expect(await within(dialog).findByText("Not retired: F-311 changed since revision")).toBeTruthy();
    expect(hub.named("RetireDialogMutation")).toHaveLength(2);
    expect(toastTexts()).toEqual([]);
  });

  it("a retired fact has Retire, Edit and Supersede disabled", async () => {
    facts["F-311"] = { ...facts["F-311"]!, validTo: t0, freshness: "RETIRED" };
    await show();
    for (const name of [/^Retire/, /^Edit/, /^Supersede/]) expect(headerButton(name).disabled).toBe(true);
    expect(headerButton(/^Retire/).parentElement!.getAttribute("title")).toBe("F-311 is retired.");
  });

  it("a fresh fact reads no source history", async () => {
    await show();
    await actAsync(() => undefined);
    expect(screen.queryByRole("region", { name: "What changed in the source" })).toBeNull();
    expect(hub.named("StaleSlotQuery")).toEqual([]);
  });

  it("a stale fact shows the slot with one source request", async () => {
    facts["F-311"]!.freshness = "CHECK";
    await show();
    expect(screen.getByRole("region", { name: "What changed in the source" })).toBeTruthy();
    await waitFor(() => expect(hub.named("StaleSlotQuery")).toHaveLength(1));
  });

  it("who verified it comes from the row that changed verifiedAt", async () => {
    facts["F-311"]!.last = { op: "update", agent: "claude", session: "s-42", changes: [{ field: "verifiedAt", from: null, to: t0 }] };
    await show();
    expect(screen.getByText(/^verified by claude, /)).toBeTruthy();
  });

  it("M marks verified by the physical key in a Cyrillic layout (the key types ь)", async () => {
    await show();
    fireEvent.keyDown(window, { key: "ь", code: "KeyM" });
    await waitFor(() => expect(hub.named("FactHeaderVerifyMutation")).toHaveLength(1));
  });

  it("in a read-only session E, M and C are used up and say why once; nothing is sent, no editor opens", async () => {
    facts["F-311"]!.checkId = "chk-1";
    await show();
    toasts.set([]);
    setReadOnly(new Date(Date.now() + 3600_000).toISOString(), new Date());
    try {
      for (const key of ["e", "m", "c", "ь"]) expect(fireEvent.keyDown(document.body, { key, code: key === "ь" ? "KeyM" : undefined }), key).toBe(false);
      await actAsync(() => undefined);
      expect(screen.queryByRole("textbox", { name: "Text" })).toBeNull();
      expect(hub.named("FactHeaderVerifyMutation")).toHaveLength(0);
      expect(hub.calls.filter((c) => /Mutation$/.test(c.name))).toEqual([]);
      expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
    } finally {
      readOnlySession.set(null);
    }
  });

  it("in a read-only session E alone says why and opens no editor, not even a hidden one", async () => {
    await show();
    toasts.set([]);
    setReadOnly(new Date(Date.now() + 3600_000).toISOString(), new Date());
    try {
      expect(fireEvent.keyDown(document.body, { key: "e" })).toBe(false);
      await actAsync(() => undefined);
      expect(saves.stillOpen()).toEqual([]);
      expect(screen.queryByRole("textbox", { name: "Text" })).toBeNull();
      expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
    } finally {
      readOnlySession.set(null);
    }
  });

  it("an action's answer in the fact's own scope never overwrites the view's scope", async () => {
    facts["F-311"]!.conflict = { ...backflow("both", ["FILE", "DATABASE"]), hubText: null };
    // The answer of markFactVerified carries the database side in the fact's own scope.
    verify = () => ({ data: { markFactVerified: { ...factNode(), verifiedAt: t0, conflict: { ...backflow("both", ["FILE", "DATABASE"]), hubText: "the hidden database text" } } } });
    await show();
    fireEvent.keyDown(window, { key: "m" });
    await waitFor(() => expect(hub.named("FactHeaderVerifyMutation")).toHaveLength(1));
    await waitFor(() => expect(hub.named("FactCardQuery").length + hub.named("useFactEditFactQuery").length).toBeGreaterThan(1));
    await actAsync(() => undefined);
    expect(screen.getByText("The database edit is not visible from this scope.")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    expect(within(await screen.findByRole("dialog")).queryByText("the hidden database text")).toBeNull();
  });

  it("back-flow conflict preselects the file edit", async () => {
    facts["F-311"]!.conflict = backflow("both", ["FILE", "DATABASE"]);
    await show();
    expect(screen.getByText("Conflict - file edit applied")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByRole("radio", { name: "Keep the file edit" }).getAttribute("aria-checked")).toBe("true");
    expect(within(dialog).getByRole("radio", { name: "Use the database edit" }).getAttribute("aria-checked")).toBe("false");
    expect(within(dialog).getByText("The file edit stays; the database edit is dropped.")).toBeTruthy();
    expect(within(dialog).getByText("Database edit (set aside)")).toBeTruthy();
    expect(within(dialog).getByText("File edit (applied)")).toBeTruthy();
    await userEvent.click(within(dialog).getByRole("button", { name: /^Apply/ }));
    await waitFor(() => expect(hub.named("FactConflictDialogMutation")).toHaveLength(1));
    expect(hub.named("FactConflictDialogMutation")[0]!.variables).toEqual({ id: "FC-7", keep: "FILE", revision: 2 });
  });

  it("a hub-retired conflict offers Retire it again, not the database edit", async () => {
    facts["F-311"]!.conflict = backflow("hub-retired", ["FILE", "RETIRE_AGAIN"]);
    await show();
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).queryByRole("radio", { name: "Use the database edit" })).toBeNull();
    await userEvent.click(within(dialog).getByRole("radio", { name: "Retire it again" }));
    await userEvent.click(within(dialog).getByRole("button", { name: /^Apply/ }));
    await waitFor(() => expect(hub.named("FactConflictDialogMutation")[0]?.variables.keep).toBe("RETIRE_AGAIN"));
  });

  it("a conflict side outside the scope is named as not visible and offers only the file edit", async () => {
    facts["F-311"]!.conflict = { ...backflow("both", ["FILE", "DATABASE"]), hubText: null };
    await show();
    expect(screen.getByText("The database edit is not visible from this scope.")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getAllByText(/The database edit is not visible from this scope\./).length).toBeGreaterThan(0);
    expect(within(dialog).getByRole<HTMLButtonElement>("radio", { name: "Use the database edit" }).disabled).toBe(true);
    expect(within(dialog).getByRole("radio", { name: "Keep the file edit" }).getAttribute("aria-checked")).toBe("true");
    await userEvent.click(within(dialog).getByRole("button", { name: /^Apply/ }));
    await waitFor(() => expect(hub.named("FactConflictDialogMutation")[0]?.variables.keep).toBe("FILE"));
  });

  it("a Save while signed out waits and the editor says so", async () => {
    await openEditor("Port 18960, behind the proxy.");
    act(() => {
      session.set("expired");
      saves.hold();
    });
    expect(within(textSlot()).getByText("Signed out: Save waits for sign-in.")).toBeTruthy();
    await userEvent.click(within(textSlot()).getByRole("button", { name: /Save/ }));
    await waitFor(() => expect(within(textSlot()).getByText("waits for sign-in")).toBeTruthy());
    expect(screen.queryByRole("textbox", { name: "Text" })).toBeNull();
    expect(updates()).toEqual([]);
  });
});

function backflow(kind: string, choices: string[]) {
  return {
    id: "FC-7",
    rowId: 7,
    hubText: "The hub listens on port 18960.",
    fileText: "The hub listens on port 18970.",
    notice: "The file edit of sandbox-notes.md was applied over a database edit",
    detectedAt: "2026-10-09T09:00:00Z",
    revision: 2,
    choices,
    kind,
    card: cards[0],
  };
}

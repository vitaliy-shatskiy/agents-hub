// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { ResumeResult } from "@agentshub/core/session/saves";
import { location$, navigate, placeOf } from "../../routes";
import { changeBus } from "../../shell/changeBus";
import { readOnlySession, setReadOnly } from "../../shell/readOnly";
import { paletteSources, registeredGroups } from "../../shell/palette";
import { projectList } from "../../shell/ProjectSwitcher";
import { toasts } from "../../shell/toasts";
import { saves, session } from "../../state";
import { fakeHub } from "../fakeHub";
import { closeTab, listTab, openTask, tabs } from "../tabs";
import { panes, TasksScreen } from "../TasksScreen";
import { fieldEdits } from "./fieldEdits";
import { jumpTarget, TaskCard } from "./TaskCard";
import { useFieldEdit, type FieldEdit } from "./useFieldEdit";

interface Stored {
  title: string;
  description: string | null;
  priority: string;
  revision: number;
  agent: string;
  session: string | null;
  status?: string;
  closedReason?: string | null;
  links: { linkId: number; type: string; outgoing: boolean; readiness: boolean; otherDisplayId: string; other: string | null }[];
  notes?: { noteId: number; text: string; createdAt: string; by: string | null }[];
}

let stored: Stored;
const owner = { agent: "owner", session: "site:aa" };

const fresh = (): Stored => ({ title: "Fix the build", description: "Old text", priority: "P2", revision: 4, agent: "owner", session: null, links: [] });

const lastChange = () => ({ at: "2026-10-09T10:05:00Z", agent: stored.agent, session: stored.session, account: null, model: null });
const other = (code: string) => ({ id: `T-${code}`, displayId: code, title: `Title of ${code}`, status: "OPEN", work: false, project: { id: "P-DEMO", colourSlot: 3 } });

function cardNode() {
  return {
    id: "T-142",
    rowId: 142,
    displayId: "DEMO-142",
    type: "task",
    title: stored.title,
    status: stored.status ?? "OPEN",
    storedStatus: stored.status ?? "OPEN",
    closedReason: stored.closedReason ?? null,
    isBlocked: false,
    priority: stored.priority,
    size: null,
    hours: null,
    description: stored.description,
    design: null,
    acceptance: null,
    deferUntil: null,
    dueAt: null,
    externalSystem: null,
    externalId: null,
    claimedBy: null,
    labels: [],
    waitingForOwner: false,
    revision: stored.revision,
    createdAt: "2026-10-01T09:00:00Z",
    updatedAt: "2026-10-09T10:05:00Z",
    blockedReason: [],
    work: false,
    project: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
    stats: { created: { at: "2026-10-01T09:00:00Z", agent: "owner", session: null }, lastChange: lastChange() },
    links: {
      totalCount: stored.links.length,
      items: stored.links.map((l) => ({ ...l, other: l.other ? other(l.other) : null })),
    },
    notes: { totalCount: stored.notes?.length ?? 0, edges: (stored.notes ?? []).map((node) => ({ cursor: String(node.noteId), node })), pageInfo: { endCursor: null, hasNextPage: false, hasPreviousPage: false, startCursor: null } },
  };
}

const writesNode = () => ({
  __typename: "Task",
  id: "T-142",
  revision: stored.revision,
  title: stored.title,
  description: stored.description,
  design: null,
  acceptance: null,
  deferUntil: null,
  dueAt: null,
  priority: stored.priority,
  stats: { lastChange: lastChange() },
});

const conflict = { errors: [{ message: "DEMO-142 changed since revision", extensions: { code: "CONFLICT" } }] };

function update(v: Record<string, unknown>) {
  if (v.revision !== stored.revision) return conflict;
  const patch = v.patch as { title?: string; description?: string; priority?: string };
  stored = { ...stored, ...patch, revision: stored.revision + 1, ...owner };
  return { data: { updateTask: { ...writesNode(), updatedAt: "2026-10-09T11:00:00Z", stats: { lastChange: lastChange(), versions: 9 } } } };
}

function agentWrites(patch: Partial<Stored>, emit = true) {
  stored = { ...stored, ...patch, revision: stored.revision + 1, agent: "claude", session: "s-42" };
  if (emit) act(() => changeBus.emit({ seq: stored.revision, truncated: false, entity: "task", entityId: 142, op: "update", at: "2026-10-09T10:06:00Z", agent: "claude", session: "s-42" }));
}

let hub: ReturnType<typeof fakeHub>;
beforeEach(() => {
  stored = fresh();
  saves.clear();
  void saves.resume();
  void fieldEdits.reset();
  toasts.set([]);
  hub = fakeHub({
    TaskCardQuery: () => ({ data: { task: cardNode() } }),
    writesTaskQuery: () => ({ data: { node: writesNode() } }),
    useFieldEditUpdateMutation: update,
  });
});
afterEach(() => {
  cleanup(); // Otherwise a mounted Tasks screen would answer the navigation below.
  saves.clear();
  navigate("/", true);
  for (const x of tabs.get().open) closeTab(x.id);
});

const titleSlot = () => screen.getByRole("region", { name: "Title" });
const titleInput = () => within(titleSlot()).getByLabelText<HTMLInputElement>("Title");
const notice = (who = "claude", session = "s-42") => `Changed by ${who} in ${session} while you were editing`;

async function openTitle(text: string) {
  const view = render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
  await screen.findByRole("heading", { name: "Fix the build" });
  await userEvent.click(within(titleSlot()).getByRole("button", { name: /Edit/ }));
  fireEvent.change(titleInput(), { target: { value: text } });
  return view;
}

const updates = () => hub.named("useFieldEditUpdateMutation").map((c) => c.variables);

describe("task card: a note being typed pins a preview tab", () => {
  it("typing a note pins the preview tab, so opening another task cannot replace it", async () => {
    openTask("DEMO-142");
    expect(tabs.get().open).toEqual([{ id: "DEMO-142", preview: true }]);
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    fireEvent.change(screen.getByLabelText("Add a note"), { target: { value: "half a thought" } });
    expect(tabs.get().open).toEqual([{ id: "DEMO-142", preview: false }]);
    openTask("DEMO-7");
    expect(tabs.get().open.map((x) => x.id)).toEqual(["DEMO-142", "DEMO-7"]);
  });
});

describe("task card: notes footers", () => {
  it("a note's session shows as the short chip, the whole id on hover; the owner's site session reads as the owner", async () => {
    const site = "site:355a1b2c-9d8e-4f00-8a1b-0123456789ab";
    const bare = "3c4d5e6f-0c3d-4e5f-9a8b-7c6d5e4f3a2b";
    stored.notes = [
      { noteId: 1, text: "From the site", createdAt: "2026-10-09T10:00:00Z", by: site },
      { noteId: 2, text: "From an agent", createdAt: "2026-10-09T10:01:00Z", by: bare },
      { noteId: 3, text: "By name", createdAt: "2026-10-09T10:02:00Z", by: "claude" },
    ];
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    const notes = within(await screen.findByRole("region", { name: "Notes" }));
    expect(notes.queryByText(site)).toBeNull();
    expect(notes.queryByText(bare)).toBeNull();
    const siteChip = notes.getByText("site · 355a1b2c").closest(".ah-session")!;
    expect(siteChip.getAttribute("title")).toContain(site);
    expect(notes.getByText("3c4d5e6f").closest(".ah-session")!.getAttribute("title")).toContain(bare);
    const footers = [...document.querySelectorAll(".ah-note .ah-prov__who")].map((x) => x.textContent);
    expect(footers).toEqual(["owner", "agent", "claude"]);
  });
});

describe("task card: the outcome of a closed task", () => {
  const outcome = () => screen.queryByRole("region", { name: "Outcome" });
  const show = async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await act(async () => Promise.resolve()); // the card listens for changes from its first effects on
  };

  it("is shown under its own label, without an editor, and goes away when the close is undone", async () => {
    stored = { ...stored, status: "DONE", closedReason: "The postcode is trimmed" };
    await show();
    expect(within(outcome()!).getByText("The postcode is trimmed")).toBeTruthy();
    expect(within(outcome()!).queryByRole("button")).toBeNull();
    agentWrites({ status: "OPEN", closedReason: null });
    await waitFor(() => expect(outcome()).toBeNull());
  });

  it.each([
    ["an open task", { status: "OPEN" }],
    ["a task closed without an outcome", { status: "DONE" }],
  ])("%s shows no outcome", async (_, patch) => {
    stored = { ...stored, ...patch };
    await show();
    expect(outcome()).toBeNull();
  });
});

describe("task card: write keys in a read-only session", () => {
  it("E S P N L and Ctrl+L open nothing and say why once; the owner's Ctrl+L opens the add-link dialog", async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    setReadOnly(new Date(Date.now() + 3600_000).toISOString(), new Date());
    try {
      const presses = [{ key: "e" }, { key: "s" }, { key: "p" }, { key: "n" }, { key: "l" }, { key: "l", ctrlKey: true }, { key: "д", code: "KeyL", ctrlKey: true }, { key: "т", code: "KeyN" }, { key: "і", code: "KeyS" }];
      for (const init of presses) expect(fireEvent.keyDown(document.body, init), JSON.stringify(init)).toBe(false);
      expect(screen.queryByRole("dialog")).toBeNull();
      expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull();
      expect(document.activeElement).toBe(document.body);
      expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
    } finally {
      readOnlySession.set(null);
    }
    fireEvent.keyDown(document.body, { key: "l", ctrlKey: true });
    expect(await screen.findByRole("dialog")).toBeTruthy();
  });
});

describe("task card: the title editor", () => {
  it("names the field once: the slot header, the box named for assistive tech only", async () => {
    await openTitle("Fix the build on CI");
    expect(within(titleSlot()).getAllByText("Title")).toHaveLength(1);
    expect(titleInput().value).toBe("Fix the build on CI");
  });
});

describe("task card: concurrent edits (D104)", () => {
  it("a conflict keeps both texts", async () => {
    await openTitle("Fix the build on CI");
    agentWrites({ title: "changed by agent" });
    expect(await screen.findByText(notice())).toBeTruthy();
    expect(titleInput().value).toBe("Fix the build on CI");
    await userEvent.click(screen.getByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Fix the build on CI")).toBeTruthy();
    expect(within(dialog).getByText("changed by agent")).toBeTruthy();
    expect(updates()).toEqual([]);
  });

  it("keep mine sends the fresh revision", async () => {
    await openTitle("Fix the build on CI");
    agentWrites({ title: "changed by agent" });
    await userEvent.click(await screen.findByRole("button", { name: "Keep mine" }));
    await waitFor(() => expect(updates()).toEqual([{ id: "T-142", revision: 5, patch: { title: "Fix the build on CI" } }]));
    await waitFor(() => expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull());
    expect(stored.title).toBe("Fix the build on CI");
    expect(screen.queryByText(notice())).toBeNull();
  });

  it("a change to another field does not raise the notice", async () => {
    await openTitle("Fix the build on CI");
    agentWrites({ description: "agent text" });
    await screen.findByText("agent text");
    expect(screen.queryByText(notice())).toBeNull();
    await userEvent.click(within(titleSlot()).getByRole("button", { name: /Save/ }));
    await waitFor(() => expect(updates().map((v) => v.revision)).toEqual([4, 5]));
    await waitFor(() => expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull());
    expect([stored.title, stored.description]).toEqual(["Fix the build on CI", "agent text"]);
    expect(screen.queryByText(notice())).toBeNull();
  });

  it("queued save meeting a conflict reopens the editor with the draft", async () => {
    await openTitle("Fix the build on CI");
    saves.hold();
    await userEvent.click(within(titleSlot()).getByRole("button", { name: /Save/ }));
    await waitFor(() => expect(within(titleSlot()).getByText("waits for sign-in")).toBeTruthy());
    expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull();
    expect(updates()).toEqual([]);
    agentWrites({ title: "changed by agent" }, false);
    let result: ResumeResult | undefined;
    await act(async () => {
      result = await saves.resume();
    });
    expect(result).toEqual({ sent: [], reopened: ["Title of DEMO-142"], failed: [], held: false });
    expect(updates().map((v) => v.revision)).toEqual([4]);
    expect(stored.title).toBe("changed by agent");
    await waitFor(() => expect(titleInput().value).toBe("Fix the build on CI"));
    expect(screen.getByText(notice())).toBeTruthy();
    expect(within(titleSlot()).getByText("Not saved: changed meanwhile.")).toBeTruthy();
    expect(within(titleSlot()).queryByText("waits for sign-in")).toBeNull();
  });

  it("a queued save whose editor was closed comes back when the card opens again", async () => {
    const view = await openTitle("Fix the build on CI");
    saves.hold();
    await userEvent.click(within(titleSlot()).getByRole("button", { name: /Save/ }));
    await waitFor(() => expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull());
    agentWrites({ title: "changed by agent" }, false);
    view.unmount();
    await act(async () => void (await saves.resume()));
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(screen.getAllByDisplayValue("Fix the build on CI").length).toBeGreaterThan(0));
  });
});

/** The first click on a menu row selects it, the second runs it. */
async function pickPriority(cell: HTMLElement, level: string) {
  await userEvent.click(within(cell).getByRole("button"));
  const item = await screen.findByRole("menuitemradio", { name: new RegExp(level) });
  await userEvent.click(item);
  if (document.contains(item)) await userEvent.click(item);
}

describe("task card: further cases", () => {
  it("Review: Tab to Theirs, Enter picks Theirs and never saves; Apply closes on their value", async () => {
    await openTitle("Fix the build on CI");
    agentWrites({ title: "changed by agent" });
    await userEvent.click(await screen.findByRole("button", { name: "Review" }));
    const dialog = await screen.findByRole("dialog");
    within(dialog).getByRole("radio", { name: "Take theirs" }).focus();
    expect(document.activeElement?.textContent).toBe("Take theirs");
    await userEvent.keyboard("{Enter}");
    expect(within(dialog).getByRole("radio", { name: "Take theirs" }).getAttribute("aria-checked")).toBe("true");
    expect(updates()).toEqual([]);
    expect(screen.getAllByDisplayValue("Fix the build on CI")).toHaveLength(1); // The dialog's region is also named Title.
    await userEvent.click(within(dialog).getByRole("button", { name: /Apply/ }));
    await waitFor(() => expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull());
    expect(updates()).toEqual([]);
    expect(within(titleSlot()).getByRole("heading", { name: "changed by agent" })).toBeTruthy();
  });

  it("Retry on a card whose read failed reads it again", async () => {
    let fail = true;
    hub = fakeHub({ TaskCardQuery: () => (fail ? new Response("down", { status: 502 }) : { data: { task: cardNode() } }) });
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    const retry = await screen.findByRole("button", { name: "Retry" });
    expect(screen.getByText("DEMO-142 could not be read.")).toBeTruthy();
    fail = false;
    await userEvent.click(retry);
    expect(await screen.findByRole("heading", { name: "Fix the build" })).toBeTruthy();
    expect(hub.named("TaskCardQuery")).toHaveLength(2);
  });

  it("a sign-in after a failed read reads the card again", async () => {
    let fail = true;
    hub = fakeHub({ TaskCardQuery: () => (fail ? new Response("down", { status: 502 }) : { data: { task: cardNode() } }) });
    session.set("expired");
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("button", { name: "Retry" });
    fail = false;
    act(() => session.set("signedIn"));
    expect(await screen.findByRole("heading", { name: "Fix the build" })).toBeTruthy();
  });

  it("priority Set again reads the task and sends with its fresh revision", async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    agentWrites({ priority: "P0" }, false);
    const cell = screen.getByRole("region", { name: "Task DEMO-142" }).querySelector<HTMLElement>("[data-card-key='priority']")!;
    await pickPriority(cell, "P1");
    expect(await screen.findByText("Changed by claude meanwhile")).toBeTruthy();
    expect(updates()).toEqual([{ id: "T-142", revision: 4, patch: { priority: "P1" } }]);
    await userEvent.click(screen.getByRole("button", { name: "Set again" }));
    await waitFor(() => expect(updates().map((v) => v.revision)).toEqual([4, 5]));
    expect(stored.priority).toBe("P1");
  });

  it("a queued priority shows the waits-for-sign-in chip", async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    saves.hold();
    const head = screen.getByRole("region", { name: "Task DEMO-142" }).querySelector("header")!;
    await pickPriority(head.querySelector<HTMLElement>("[data-card-key='priority']")!, "P1");
    expect(await within(head).findByText("waits for sign-in")).toBeTruthy();
    expect(updates()).toEqual([]);
  });

  it("clear() takes the waits-for-sign-in marks with the old session's Saves", async () => {
    await openTitle("Fix the build on CI");
    saves.hold();
    await userEvent.click(within(titleSlot()).getByRole("button", { name: /Save/ }));
    await waitFor(() => expect(within(titleSlot()).getByText("waits for sign-in")).toBeTruthy());
    act(() => saves.clear());
    expect(within(titleSlot()).queryByText("waits for sign-in")).toBeNull();
  });

  it("a linked task you cannot see still sorts by readiness and is marked", async () => {
    stored.links = [
      { linkId: 1, type: "related", outgoing: true, readiness: false, otherDisplayId: "XY-1", other: null },
      { linkId: 2, type: "blocks", outgoing: true, readiness: true, otherDisplayId: "XY-2", other: null },
    ];
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    const hidden = await screen.findByRole("list", { name: "Not visible here" });
    const rows = within(hidden).getAllByRole("listitem");
    expect(rows.map((r) => r.textContent)).toEqual(["blocksreadinessXY-2", "relatedXY-1"]);
  });

  it("Answer takes the question and the context note from Waiting for you", async () => {
    stored.description = "Description first paragraph.";
    hub = fakeHub({
      TaskCardQuery: () => ({ data: { task: { ...cardNode(), waitingForOwner: true } } }),
      CardHeaderWaitingQuery: () => ({
        data: {
          waitingForMe: {
            pageInfo: { hasNextPage: false, endCursor: null },
            edges: [
              {
                node: { question: "Which port?", contextNote: "Tried 8080.", task: { id: "T-142", links: { items: [{ linkId: 7, type: "waits-for", outgoing: false, readiness: true, otherDisplayId: "DEMO-9", other: other("DEMO-9") }] } } },
              },
            ],
          },
        },
      }),
    });
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await userEvent.click(await screen.findByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getAllByText("Which port?").length).toBeGreaterThan(0);
    expect(within(dialog).getAllByText("Tried 8080.").length).toBeGreaterThan(0);
    expect(dialog.textContent).toContain("DEMO-9");
  });
});

let api: FieldEdit;
function Harness() {
  api = useFieldEdit({ taskId: "T-142", field: "title", label: "Title of DEMO-142", base: stored.title, revision: 4, by: { who: "owner", kind: "owner" } });
  return null;
}

describe("useFieldEdit", () => {
  it("direct save reopened by a conflict reports reopened, not sent", async () => {
    render(<Harness />, { wrapper: hub.wrapper });
    act(() => api.start());
    act(() => api.setDraft("Fix the build on CI"));
    stored = { ...stored, title: "changed by agent", revision: 5, agent: "claude", session: "s-42" };
    let r: string | undefined;
    await act(async () => {
      r = await api.save();
    });
    expect(r).toBe("reopened");
    expect(updates().map((v) => v.revision)).toEqual([4]);
    expect(api.editing).toBe(true);
    expect(api.draft).toBe("Fix the build on CI");
    expect(api.notice?.theirs).toBe("changed by agent");
    expect(api.foot?.text).toBe("Not saved: changed meanwhile.");
  });

  it("a direct save answered sent closes the editor", async () => {
    render(<Harness />, { wrapper: hub.wrapper });
    act(() => api.start());
    act(() => api.setDraft("New title"));
    let r: string | undefined;
    await act(async () => {
      r = await api.save();
    });
    expect(r).toBe("sent");
    expect(api.editing).toBe(false);
  });
});

describe("task card: links and navigation", () => {
  it("the readiness links are first and marked", async () => {
    stored.links = [
      { linkId: 1, type: "related", outgoing: true, readiness: false, otherDisplayId: "DEMO-7", other: "DEMO-7" },
      { linkId: 2, type: "blocks", outgoing: false, readiness: true, otherDisplayId: "DEMO-9", other: "DEMO-9" },
      { linkId: 3, type: "related", outgoing: true, readiness: false, otherDisplayId: "XY-3", other: null },
    ];
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    const links = await screen.findByRole("region", { name: "Links" });
    const groups = within(links).getAllByRole("region");
    expect(groups.map((g) => g.getAttribute("aria-label"))).toEqual(["blocks links", "related links"]);
    expect(within(groups[0]!).getByText("readiness")).toBeTruthy();
    expect(within(groups[1]!).queryByText("readiness")).toBeNull();
    const hidden = within(links).getByRole("list", { name: "Not visible here" });
    expect(hidden.textContent).toContain("XY-3");
    expect(within(links).queryByText("Title of XY-3")).toBeNull();
    fireEvent.keyDown(window, { key: "l" });
    const dialog = await screen.findByRole("dialog");
    const types = within(dialog).getAllByRole("radio");
    expect(types.slice(0, 4).map((r) => r.textContent)).toEqual(["blocksreadiness", "parent-childreadiness", "waits-forreadiness", "conditional-blocksreadiness"]);
    expect(types[4]!.textContent).not.toContain("readiness");
  });

  it("a waiting task's Answer opens the answer dialog with the description's first paragraph as the question", async () => {
    stored.description = "Which port should it use?\n\nMore context.";
    hub = fakeHub({ TaskCardQuery: () => ({ data: { task: { ...cardNode(), waitingForOwner: true } } }) });
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await userEvent.click(await screen.findByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getAllByText("Which port should it use?").length).toBeGreaterThan(0);
  });

  it("Esc returns to the list with the selection kept", async () => {
    projectList.set(null);
    hub = fakeHub({
      ...{ TaskCardQuery: () => ({ data: { task: cardNode() } }) },
      ProjectSwitcherQuery: () => ({ data: { projects: { edges: [], pageInfo: { hasNextPage: false } } } }),
      TaskTreeCountsQuery: () => ({ data: { viewCounts: [], waitingForMe: { totalCount: 0 } } }),
      TaskInspectorTaskQuery: () => ({ data: { task: cardNode() } }),
    });
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
    navigate("/tasks/DEMO-142?project=DEMO&task=DEMO-7", true);
    render(
      <TasksScreen place={placeOf("/tasks/DEMO-142")}>
        {(s) => (
          <div>
            {s.left}
            {s.main}
            {s.right}
          </div>
        )}
      </TasksScreen>,
      { wrapper: hub.wrapper },
    );
    within(await screen.findByRole("region", { name: "Task DEMO-142" })).getByRole("heading", { name: "Fix the build" });
    expect(tabs.get().active).toBe("DEMO-142");
    await userEvent.click(within(titleSlot()).getByRole("button", { name: /Edit/ }));
    fireEvent.keyDown(titleInput(), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull());
    expect(tabs.get().active).toBe("DEMO-142");
    fireEvent.keyDown(document.body, { key: "Escape" });
    await waitFor(() => expect(tabs.get().active).toBe(listTab));
    await waitFor(() => expect(location$.get()).toBe("/tasks?project=DEMO&task=DEMO-7"));
  });

  it("palette: no blind id jump - a typed id is offered only as the task the hub found", () => {
    expect(
      registeredGroups(paletteSources.get(), "dm-142")
        .flatMap((g) => g.items)
        .filter((i) => i.id.startsWith("open-task:")),
    ).toEqual([]);
  });

  it("palette: a found task opens keeping the list's address (filter, selection), not another card's moment", () => {
    navigate("/tasks/DEMO-7?project=DEMO&task=DEMO-3&asof=2026-10-03T14%3A20%3A00Z", true);
    expect(jumpTarget("DEMO-142")).toBe("/tasks/DEMO-142?project=DEMO&task=DEMO-3");
    navigate("/facts?q=x", true);
    expect(jumpTarget("DEMO-142")).toBe("/tasks/DEMO-142");
  });

  it("E, L and Ctrl+L act by the physical key in a Cyrillic layout; a Cyrillic letter typed into a field stays text", async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    const titles = () => document.querySelectorAll("input[aria-label^='Title']");
    expect(fireEvent.keyDown(screen.getByLabelText("Add a note"), { key: "у", code: "KeyE" })).toBe(true);
    expect(titles()).toHaveLength(0);
    // On RU and UK layouts the E key types another letter: the title editor still opens.
    fireEvent.keyDown(document.body, { key: "у", code: "KeyE" });
    await waitFor(() => expect(titles()).toHaveLength(1));
    fireEvent.keyDown(titleInput(), { key: "Escape" });
    await waitFor(() => expect(titles()).toHaveLength(0));
    // Ctrl+L by its physical key.
    fireEvent.keyDown(document.body, { key: "д", code: "KeyL", ctrlKey: true });
    expect(await screen.findByRole("dialog")).toBeTruthy();
  });

  it("Ctrl+L and Ctrl+Shift+C typed inside a dialog or a menu are theirs", async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    for (const role of ["dialog", "menu"]) {
      const box = document.createElement("div");
      box.setAttribute("role", role);
      const input = document.createElement("input");
      box.append(input);
      document.body.append(box);
      expect(fireEvent.keyDown(input, { key: "l", ctrlKey: true })).toBe(true); // true: nobody called preventDefault.
      expect(fireEvent.keyDown(input, { key: "C", ctrlKey: true, shiftKey: true })).toBe(true);
      box.remove();
    }
    expect(screen.queryByRole("dialog", { name: /link/i })).toBeNull();
  });
});

describe("task card tabs", () => {
  const nodeOf = (code: string) => {
    const n = Number(code.slice(code.indexOf("-") + 1));
    return { ...cardNode(), id: `T-${n}`, rowId: n, displayId: code, title: `Title of ${code}` };
  };
  const listStub = () => <span data-testid="list-pane">list</span>;
  let savedList: typeof panes.list;
  beforeEach(() => {
    savedList = panes.list;
    panes.list = listStub;
    projectList.set(null);
    hub = fakeHub({
      TaskCardQuery: (v) => ({ data: { task: nodeOf(String(v.code)) } }),
      writesTaskQuery: () => ({ data: { node: writesNode() } }),
      useFieldEditUpdateMutation: update,
      ProjectSwitcherQuery: () => ({ data: { projects: { edges: [], pageInfo: { hasNextPage: false } } } }),
      TaskTreeCountsQuery: () => ({ data: { viewCounts: [], waitingForMe: { totalCount: 0 } } }),
      TaskInspectorTaskQuery: (v) => ({ data: { task: nodeOf(String(v.code)) } }),
    });
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
  });
  afterEach(() => void (panes.list = savedList));

  const tab = (name: string) => screen.getByRole("tab", { name: new RegExp(`^${name}`) });
  const cardRegion = (code: string) => screen.getByRole("region", { name: `Task ${code}` });

  it("a tab switch keeps an open editor's draft; nothing is sent; the hidden card takes no key", async () => {
    navigate("/tasks/DEMO-1?project=DEMO", true);
    render(
      <TasksScreen place={placeOf("/tasks/DEMO-1")}>
        {(s) => (
          <div>
            {s.left}
            {s.main}
            {s.right}
          </div>
        )}
      </TasksScreen>,
      { wrapper: hub.wrapper },
    );
    const one = await screen.findByRole("region", { name: "Task DEMO-1" });
    const description = within(one).getByRole("region", { name: "Description" });
    await userEvent.click(within(description).getByRole("button", { name: /Edit/ }));
    fireEvent.change(within(description).getByRole("textbox"), { target: { value: "a draft that must survive" } });

    await userEvent.click(tab("Tasks"));
    await waitFor(() => expect(tabs.get().active).toBe(listTab));
    expect(screen.getByTestId("list-pane")).toBeTruthy();
    expect(screen.queryByRole("region", { name: "Task DEMO-1" })).toBeNull();
    fireEvent.keyDown(document.body, { key: "e" });
    expect(document.querySelectorAll("input[aria-label^='Title']")).toHaveLength(0);

    act(() => navigate("/tasks/DEMO-2?project=DEMO"));
    await screen.findByRole("region", { name: "Task DEMO-2" });
    await userEvent.click(tab("DEMO-1"));
    await waitFor(() => expect(tabs.get().active).toBe("DEMO-1"));
    const back = within(cardRegion("DEMO-1")).getByRole("region", { name: "Description" });
    expect(within(back).getByRole<HTMLTextAreaElement>("textbox").value).toBe("a draft that must survive");
    expect(updates()).toEqual([]);
    expect(hub.named("TaskCardQuery").filter((c) => c.variables.code === "DEMO-1")).toHaveLength(1);
  });

  it("a closed tab drops its card", async () => {
    navigate("/tasks/DEMO-1?project=DEMO", true);
    render(
      <TasksScreen place={placeOf("/tasks/DEMO-1")}>
        {(s) => (
          <div>
            {s.left}
            {s.main}
            {s.right}
          </div>
        )}
      </TasksScreen>,
      { wrapper: hub.wrapper },
    );
    await screen.findByRole("region", { name: "Task DEMO-1" });
    act(() => closeTab("DEMO-1"));
    await waitFor(() => expect(tabs.get().active).toBe(listTab));
    expect(document.querySelector("[aria-label='Task DEMO-1']")).toBeNull();
  });
});

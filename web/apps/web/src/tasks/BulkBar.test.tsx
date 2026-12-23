// @vitest-environment jsdom
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { BulkBar, staleCodes } from "./BulkBar";
import { fakeHub } from "./fakeHub";
import type { TaskRow } from "./TaskList";

const row = (n: number, o: Partial<TaskRow> = {}): TaskRow => ({
  id: `T${n}`,
  rowId: n,
  code: `DEMO-${n}`,
  type: "task",
  title: `Task ${n}`,
  status: "open",
  stored: "open",
  isBlocked: false,
  blockedReason: [],
  priority: "P2",
  size: null,
  hours: null,
  labels: [],
  deferUntil: null,
  dueAt: null,
  revision: n,
  work: false,
  createdAt: "2026-10-09T10:00:00Z",
  updatedAt: "2026-10-09T10:00:00Z",
  project: { key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
  by: { agent: "owner", session: null, at: "2026-10-09T10:00:00Z" },
  ...o,
});

const changed = (n: number, extra: Record<string, unknown> = {}) => ({ id: `T${n}`, status: "DONE", storedStatus: "DONE", isBlocked: false, revision: n + 1, updatedAt: "2026-10-09T11:00:00Z", ...extra });
const stale = (...ids: string[]) => ({ errors: [{ message: "stale", extensions: { code: "CONFLICT", stale: ids.map((id) => ({ id, revision: 99 })) } }], data: null });

let hub: ReturnType<typeof fakeHub>;
const onKeep = vi.fn();
const refresh = vi.fn(() => Promise.resolve([]));
const onDuplicate = vi.fn();

function mount(tasks: TaskRow[], handlers: Parameters<typeof fakeHub>[0], overCap = false) {
  hub = fakeHub(handlers);
  render(<BulkBar tasks={tasks} limit={100} overCap={overCap} onKeep={onKeep} refresh={refresh} onDuplicate={onDuplicate} />, { wrapper: hub.wrapper });
}

/** A menu row acts on the second click: the first one selects it. */
async function pick(name: string | RegExp) {
  const item = await screen.findByRole("menuitem", { name });
  await userEvent.click(item);
  await userEvent.click(item);
}

beforeEach(() => {
  onKeep.mockClear();
  refresh.mockClear();
  onDuplicate.mockClear();
});

describe("BulkBar", () => {
  it("bulk priority with a stale row changes nothing and names it", async () => {
    mount([row(7), row(9)], { BulkBarPriorityMutation: () => stale("T7") });
    await userEvent.click(screen.getByRole("button", { name: /Set priority/ }));
    await pick("P0");
    expect(await screen.findByText("DEMO-7 changed meanwhile: nothing was changed. Review it and apply again.")).toBeTruthy();
    expect(hub.named("BulkBarPriorityMutation")[0]!.variables).toEqual({
      tasks: [
        { id: "T7", revision: 7 },
        { id: "T9", revision: 9 },
      ],
      priority: "P0",
    });
    await waitFor(() => expect(refresh).toHaveBeenCalledWith(["T7"]));
    expect(onKeep).not.toHaveBeenCalled();
  });

  it("several stale rows are all named", async () => {
    mount([row(7), row(9), row(11)], { BulkBarPriorityMutation: () => stale("T7", "T11") });
    await userEvent.click(screen.getByRole("button", { name: /Set priority/ }));
    await pick("P1");
    expect(await screen.findByText("DEMO-7, DEMO-11 changed meanwhile: nothing was changed. Review them and apply again.")).toBeTruthy();
    expect(refresh).toHaveBeenCalledWith(["T7", "T11"]);
  });

  it("a priority change that goes through clears the selection", async () => {
    mount([row(7), row(9)], {
      BulkBarPriorityMutation: () => ({
        data: {
          setTasksPriority: [
            { id: "T7", priority: "P0", revision: 8, updatedAt: "2026-10-09T11:00:00Z" },
            { id: "T9", priority: "P0", revision: 10, updatedAt: "2026-10-09T11:00:00Z" },
          ],
        },
      }),
    });
    await userEvent.click(screen.getByRole("button", { name: /Set priority/ }));
    await pick("P0");
    await waitFor(() => expect(onKeep).toHaveBeenCalledWith(new Set()));
  });

  it("bulk close skips blocked tasks and says which", async () => {
    const blocked = row(9, { status: "blocked", isBlocked: true, blockedReason: ["blocked by DEMO-3 (open)"] });
    mount([row(7), blocked], { useStatusChangeSetManyMutation: () => ({ data: { setTasksStatus: [changed(7)] } }) });
    await userEvent.click(screen.getByRole("button", { name: /Set status/ }));
    await pick("done");
    expect(await screen.findByText(/Not changed: DEMO-9\./)).toBeTruthy();
    expect(hub.named("useStatusChangeSetManyMutation")[0]!.variables).toEqual({ tasks: [{ id: "T7", revision: 7 }], status: "DONE" });
    expect(onKeep).toHaveBeenCalledWith(new Set(["T9"]));
  });

  it("BLOCKED and DEFERRED are not offered for many tasks", async () => {
    mount([row(7), row(9)], {});
    await userEvent.click(screen.getByRole("button", { name: /Set status/ }));
    const names = (await screen.findAllByRole("menuitem")).map((i) => i.textContent);
    expect(names).toEqual(["open", "in progress", "waiting for owner", "watch", "done", "dropped"]);
  });

  it("Drop sends dropped", async () => {
    mount([row(7)], { useStatusChangeSetManyMutation: () => ({ data: { setTasksStatus: [changed(7, { status: "DROPPED", storedStatus: "DROPPED" })] } }) });
    await userEvent.click(screen.getByRole("button", { name: "Drop" }));
    await waitFor(() => expect(hub.named("useStatusChangeSetManyMutation")[0]!.variables).toEqual({ tasks: [{ id: "T7", revision: 7 }], status: "DROPPED" }));
  });

  it("add label sends each row's revision; a stale row names itself", async () => {
    mount([row(7), row(9)], { BulkBarLabelMutation: () => stale("T9") });
    await userEvent.click(screen.getByRole("button", { name: "Add label" }));
    await userEvent.type(await screen.findByLabelText("Label"), "needs-owner{Enter}");
    expect(await screen.findByText(/DEMO-9 changed meanwhile/)).toBeTruthy();
    expect(hub.named("BulkBarLabelMutation")[0]!.variables).toEqual({
      tasks: [
        { id: "T7", revision: 7 },
        { id: "T9", revision: 9 },
      ],
      label: "needs-owner",
      present: true,
    });
  });

  it("remove label sends present false", async () => {
    mount([row(7)], { BulkBarLabelMutation: () => ({ data: { setTasksLabel: [{ id: "T7", labels: [], revision: 8, updatedAt: "2026-10-09T11:00:00Z", waitingForOwner: false }] } }) });
    await userEvent.click(screen.getByRole("button", { name: "Remove label" }));
    const dialog = await screen.findByRole("dialog");
    await userEvent.type(within(dialog).getByLabelText("Label"), "x");
    await userEvent.click(within(dialog).getByRole("button", { name: /^Remove/ }));
    await waitFor(() => expect(hub.named("BulkBarLabelMutation")[0]!.variables).toMatchObject({ label: "x", present: false }));
  });

  it("past the limit it says how many are the most", () => {
    mount([row(7)], {}, true);
    expect(screen.getByText("100 is the most at once")).toBeTruthy();
  });

  it("Close as duplicate is not offered for a closed task", () => {
    mount([row(7, { status: "done", stored: "done" })], {});
    expect(screen.queryByRole("button", { name: /Close as duplicate/ })).toBeNull();
  });

  it("Close as duplicate is for one task", () => {
    mount([row(7), row(9)], {});
    expect(screen.getByRole<HTMLButtonElement>("button", { name: /Close as duplicate/ }).disabled).toBe(true);
  });

  it("staleCodes reads display ids when the hub sends them", () => {
    const e = new Error("x") as Error & { source: unknown };
    e.source = { errors: [{ extensions: { code: "CONFLICT", stale: [{ id: "T7", displayId: "DEMO-70" }] } }] };
    expect(staleCodes(e, [row(7)])).toEqual(["DEMO-70"]);
  });
});

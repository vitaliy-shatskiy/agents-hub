// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { commitLocalUpdate } from "react-relay";
import { beforeEach, describe, expect, it } from "vitest";
import { DeferDialog } from "./dialogs/DeferDialog";
import { StartBlockedDialog } from "./dialogs/StartBlockedDialog";
import { fakeHub } from "./fakeHub";
import { useStatusChange, type StatusResult, type StatusTask } from "./useStatusChange";

const open: StatusTask = { id: "T1", code: "DEMO-1", revision: 4, status: "open", stored: "open", isBlocked: false };
const blockedOpen: StatusTask = { id: "T2", code: "DEMO-2", revision: 7, status: "blocked", stored: "open", isBlocked: true };
const open3: StatusTask = { id: "T3", code: "DEMO-3", revision: 2, status: "open", stored: "open", isBlocked: false };

const node = (id: string, status: string, revision: number) => ({ id, status, storedStatus: status, isBlocked: false, revision, updatedAt: "2026-10-09T10:00:00Z", deferUntil: null });
const fresh = (id: string, status: string, revision: number) => ({
  __typename: "Task",
  ...node(id, status, revision),
  stats: { lastChange: { at: "2026-10-09T10:05:00Z", agent: "claude", session: "s-42" } },
});

let hub: ReturnType<typeof fakeHub>;
let api: ReturnType<typeof useStatusChange>;

function Host() {
  api = useStatusChange();
  return (
    <>
      <StartBlockedDialog />
      <DeferDialog />
    </>
  );
}

function mount(handlers: Parameters<typeof fakeHub>[0]) {
  hub = fakeHub(handlers);
  render(<Host />, { wrapper: hub.wrapper });
}

beforeEach(() => {
  hub = undefined as never;
});

describe("useStatusChange", () => {
  it("starting a blocked open task asks first and sends on confirm", async () => {
    mount({ useStatusChangeSetMutation: (v) => ({ data: { setTaskStatus: node(String(v.id), "IN_PROGRESS", 8) } }) });
    let result: Promise<StatusResult> = Promise.resolve("done");
    act(() => {
      result = api.change(blockedOpen, "in_progress");
    });
    expect(await screen.findByText("DEMO-2 is still blocked. Start it anyway?")).toBeTruthy();
    expect(hub.calls).toHaveLength(0);
    await userEvent.click(screen.getByRole("button", { name: /Start anyway/ }));
    expect(await result).toBe("done");
    expect(hub.named("useStatusChangeSetMutation").map((c) => c.variables)).toEqual([{ id: "T2", revision: 7, status: "IN_PROGRESS", deferUntil: null }]);
  });

  it("cancelling the question sends nothing", async () => {
    mount({});
    let result: Promise<StatusResult> = Promise.resolve("done");
    act(() => {
      result = api.change(blockedOpen, "in_progress");
    });
    await userEvent.click(await screen.findByRole("button", { name: /Cancel/ }));
    expect(await result).toBe("cancelled");
    expect(hub.calls).toHaveLength(0);
  });

  it("deferring asks for a date and sends it", async () => {
    mount({ useStatusChangeSetMutation: (v) => ({ data: { setTaskStatus: node(String(v.id), "DEFERRED", 5) } }) });
    let result: Promise<StatusResult> = Promise.resolve("done");
    act(() => {
      result = api.change(open, "deferred");
    });
    const input = await screen.findByLabelText("Date (DD.MM.YYYY)");
    fireEvent.change(input, { target: { value: "12.10.2099" } });
    await userEvent.click(screen.getByRole("button", { name: /^Defer/ }));
    expect(await result).toBe("done");
    const sent = hub.named("useStatusChangeSetMutation")[0]!.variables;
    expect(sent).toMatchObject({ id: "T1", revision: 4, status: "DEFERRED" });
    const until = new Date(String(sent.deferUntil));
    expect([until.getFullYear(), until.getMonth() + 1, until.getDate()]).toEqual([2099, 10, 12]);
  });

  it("a refused move sends nothing", async () => {
    mount({});
    expect(await api.change(blockedOpen, "done")).toBe("refused");
    expect(await api.change(open, "blocked")).toBe("refused");
    expect(hub.calls).toHaveLength(0);
  });

  it("changeMany to done sends only the tasks that are not blocked and reports the refused", async () => {
    mount({ useStatusChangeSetManyMutation: (v) => ({ data: { setTasksStatus: (v.tasks as { id: string }[]).map((x) => node(x.id, "DONE", 9)) } }) });
    const r = await api.changeMany([open, blockedOpen, open3], "done");
    expect(r).toEqual({ changed: 2, refused: ["DEMO-2"], stale: [], failed: false });
    expect(hub.named("useStatusChangeSetManyMutation").map((c) => c.variables)).toEqual([
      {
        tasks: [
          { id: "T1", revision: 4 },
          { id: "T3", revision: 2 },
        ],
        status: "DONE",
      },
    ]);
  });

  it("a CONFLICT naming stale tasks reports their codes and changes nothing", async () => {
    mount({
      useStatusChangeSetManyMutation: () => ({
        data: null,
        errors: [{ message: "changed meanwhile", extensions: { code: "CONFLICT", stale: [{ id: 3, displayId: "DEMO-3", revision: 5 }] } }],
      }),
    });
    act(() =>
      commitLocalUpdate(hub.env, (s) => {
        for (const id of ["T1", "T3"]) s.create(id, "Task").setValue("OPEN", "status");
      }),
    );
    const r = await api.changeMany([open, open3], "done");
    expect(r).toEqual({ changed: 0, refused: [], stale: ["DEMO-3"], failed: false });
    expect(hub.calls).toHaveLength(1);
    expect(["T1", "T3"].map((id) => hub.env.getStore().getSource().get(id)?.status as unknown)).toEqual(["OPEN", "OPEN"]);
  });

  it("a single CONFLICT on a field they left alone resends once with the fresh revision", async () => {
    let first = true;
    mount({
      useStatusChangeSetMutation: (v) => {
        if (first) {
          first = false;
          return { data: null, errors: [{ message: "changed meanwhile", extensions: { code: "CONFLICT", entity: "task", id: "T1", revision: 6 } }] };
        }
        return { data: { setTaskStatus: node(String(v.id), "DONE", 7) } };
      },
      useStatusChangeTaskQuery: () => ({ data: { node: fresh("T1", "OPEN", 6) } }),
    });
    expect(await api.change(open, "done")).toBe("done");
    expect(hub.named("useStatusChangeSetMutation").map((c) => c.variables.revision)).toEqual([4, 6]);
  });

  it("a single CONFLICT where they changed the status is a conflict, nothing resent", async () => {
    mount({
      useStatusChangeSetMutation: () => ({ data: null, errors: [{ message: "changed meanwhile", extensions: { code: "CONFLICT", entity: "task", id: "T1", revision: 6 } }] }),
      useStatusChangeTaskQuery: () => ({ data: { node: fresh("T1", "WAITING", 6) } }),
    });
    expect(await api.change(open, "done")).toEqual({ conflict: true, theirs: "waiting", by: { agent: "claude", session: "s-42", at: "2026-10-09T10:05:00Z" } });
    await waitFor(() => expect(hub.named("useStatusChangeSetMutation")).toHaveLength(1));
  });

  it("a hub that does not answer is failed, not refused", async () => {
    mount({ useStatusChangeSetMutation: () => new Response("down", { status: 502 }) });
    expect(await api.change(open, "done")).toBe("failed");
  });

  it("the hub's REFUSED is refused", async () => {
    mount({ useStatusChangeSetMutation: () => ({ data: null, errors: [{ message: "no", extensions: { code: "REFUSED" } }] }) });
    expect(await api.change(open, "done")).toBe("refused");
  });
});

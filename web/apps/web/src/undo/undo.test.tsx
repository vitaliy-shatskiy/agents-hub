// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlySession } from "../shell/readOnly";
import { toasts } from "../shell/toasts";
import { changesOf } from "../tasks/card/HistoryTab";
import { fakeHub } from "../tasks/fakeHub";
import { UndoHost } from "./UndoHost";

interface Line {
  field: string;
  text: string;
  conflict?: boolean;
  confirmable?: boolean;
  reason?: string | null;
}

const step = (writeId: number, code: string, lines: Line[]) => ({
  writeId,
  at: "2026-10-22T10:00:00Z",
  tasks: [{ taskId: `T${writeId}`, displayId: code, revision: writeId }],
  changes: lines.map((l) => ({
    entity: "task",
    entityId: writeId,
    taskDisplayId: code,
    kind: "FIELD",
    field: l.field,
    text: l.text,
    owner: "P2",
    current: l.conflict ? "P3" : "P2",
    result: "P1",
    conflict: l.conflict ?? false,
    confirmable: l.confirmable ?? true,
    reason: l.reason ?? null,
    currentBy: l.conflict ? { at: "2026-10-22T10:05:00Z", agent: "a1", session: "s1" } : null,
  })),
});

let stack: ReturnType<typeof step>[];
let hub: ReturnType<typeof fakeHub>;
let applyAnswer: (v: Record<string, unknown>) => unknown;

const preview = (v: Record<string, unknown>) => {
  const n = Number(v.steps);
  return { data: { undoPreview: { more: stack.length > n, capReached: false, steps: stack.slice(0, n) } } };
};

const ctrlZ = (over: Partial<{ shiftKey: boolean }> = {}) => act(() => void fireEvent.keyDown(window, { key: over.shiftKey ? "Z" : "z", code: "KeyZ", ctrlKey: true, ...over }));
const enter = () => act(() => void fireEvent.keyDown(window, { key: "Enter", code: "Enter" }));

function mount() {
  hub = fakeHub({ useUndoPreviewQuery: preview, useUndoApplyMutation: (v) => applyAnswer(v) });
  return render(<UndoHost />, { wrapper: hub.wrapper });
}

beforeEach(() => {
  toasts.set([]);
  readOnlySession.set(null);
  stack = [step(2, "DEMO-2", [{ field: "priority", text: "priority P2 -> P3" }]), step(1, "DEMO-1", [{ field: "priority", text: "priority P1 -> P2" }])];
  applyAnswer = () => ({ data: { applyUndo: { reverted: 1, kept: 0, tasks: [] } } });
});
afterEach(() => readOnlySession.set(null));

describe("UndoHost", () => {
  it("Ctrl+Z previews the newest step, Ctrl+Z again adds the next, Enter applies them", async () => {
    mount();
    ctrlZ();
    expect(await screen.findByText("priority P2 -> P3")).toBeTruthy();
    expect(screen.queryByText("priority P1 -> P2")).toBeNull();
    ctrlZ();
    expect(await screen.findByText("priority P1 -> P2")).toBeTruthy();
    enter();
    await waitFor(() => expect(hub.named("useUndoApplyMutation")).toHaveLength(1));
    const sent = hub.named("useUndoApplyMutation")[0]!.variables as { direction: string; steps: { writeId: number }[] };
    expect([sent.direction, sent.steps.map((s) => s.writeId)]).toEqual(["UNDO", [2, 1]]);
    await waitFor(() => expect(toasts.get().some((x) => x.text === "Undone: 1 change")).toBe(true));
  });

  it("Esc closes and writes nothing; every open reads the hub anew", async () => {
    mount();
    ctrlZ();
    await screen.findByText("priority P2 -> P3");
    act(() => {
      fireEvent.keyDown(document.activeElement ?? window, { key: "Escape", code: "Escape" });
    });
    await waitFor(() => expect(screen.queryByText("priority P2 -> P3")).toBeNull());
    ctrlZ();
    await screen.findByText("priority P2 -> P3");
    expect(hub.named("useUndoPreviewQuery")).toHaveLength(2);
    expect(hub.named("useUndoApplyMutation")).toHaveLength(0);
  });

  it("Ctrl+Shift+Z opens the redo preview", async () => {
    mount();
    ctrlZ({ shiftKey: true });
    await screen.findByText("priority P2 -> P3");
    expect(hub.named("useUndoPreviewQuery")[0]!.variables.direction).toBe("REDO");
  });

  it("a read-only session: the key says why, no preview, no write", async () => {
    readOnlySession.set({ until: new Date(Date.now() + 60_000), ended: false });
    mount();
    ctrlZ();
    await waitFor(() => expect(toasts.get().length).toBe(1));
    expect(hub.calls).toHaveLength(0);
  });

  it("an empty stack: a toast, no dialog", async () => {
    stack = [];
    mount();
    ctrlZ();
    await waitFor(() => expect(toasts.get().some((x) => x.title === "Nothing to undo")).toBe(true));
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("a conflict is confirmed only by its choice; unchosen it is not sent", async () => {
    stack = [step(3, "DEMO-3", [{ field: "priority", text: "priority P2 -> P3", conflict: true }])];
    mount();
    ctrlZ();
    await screen.findByText("Undo this too");
    enter();
    await waitFor(() => expect(hub.named("useUndoApplyMutation")).toHaveLength(1));
    const first = hub.named("useUndoApplyMutation")[0]!.variables as { steps: { confirmed: unknown[] }[] };
    expect(first.steps[0]!.confirmed).toEqual([]);
    await waitFor(() => expect(screen.queryByText("Undo this too")).toBeNull());

    ctrlZ();
    await waitFor(() => expect(hub.named("useUndoPreviewQuery")).toHaveLength(2));
    await act(async () => void fireEvent.click(await screen.findByText("Undo this too")));
    enter();
    await waitFor(() => expect(hub.named("useUndoApplyMutation")).toHaveLength(2));
    const second = hub.named("useUndoApplyMutation")[1]!.variables as { steps: { confirmed: unknown[] }[] };
    expect(second.steps[0]!.confirmed).toEqual([{ entity: "task", entityId: 3, field: "priority" }]);
  });

  it("UNDO_STACK_CHANGED reads the preview anew and says so; the toast counts the kept lines", async () => {
    let calls = 0;
    applyAnswer = () => (++calls === 1 ? { errors: [{ message: "the undo stack changed", extensions: { code: "CONFLICT", reason: "UNDO_STACK_CHANGED" } }] } : { data: { applyUndo: { reverted: 2, kept: 1, tasks: [] } } });
    mount();
    ctrlZ();
    await screen.findByText("priority P2 -> P3");
    enter();
    await waitFor(() => expect(toasts.get().some((x) => x.text?.includes("moved on"))).toBe(true));
    expect(hub.named("useUndoPreviewQuery")).toHaveLength(2);
    enter();
    await waitFor(() => expect(toasts.get().some((x) => x.text === "Undone: 2 changes, 1 kept")).toBe(true));
  });

  it("history marks the rows an undo or redo wrote, and a note hidden by undo", () => {
    const row = { kind: "task", op: "update", changes: [{ field: "priority", from: "P2", to: "P1" }], text: null, cause: null };
    expect(changesOf({ ...row, marker: "undo" }).at(-1)).toEqual({ field: "By", note: "your undo" });
    expect(changesOf({ ...row, marker: "redo" }).at(-1)).toEqual({ field: "By", note: "your redo" });
    expect(changesOf({ ...row, marker: null })).toHaveLength(1);
    expect(changesOf({ kind: "note", op: "hidden", changes: [], text: "mine", cause: null, marker: "undo" })[0]).toEqual({ field: "Note", note: "mine (hidden by undo)" });
  });

  it("Enter on a focused control (Cancel, a choice) presses that control, never applies", async () => {
    stack = [step(3, "DEMO-3", [{ field: "priority", text: "priority P2 -> P3", conflict: true }])];
    mount();
    ctrlZ();
    const choice = await screen.findByText("Undo this too");
    act(() => {
      fireEvent.keyDown(screen.getByRole("button", { name: /Cancel/ }), { key: "Enter", code: "Enter" });
    });
    await pastWindow(20);
    expect(hub.named("useUndoApplyMutation")).toHaveLength(0);
    act(() => {
      fireEvent.keyDown(choice, { key: "Enter", code: "Enter" });
    });
    await pastWindow(20);
    expect(hub.named("useUndoApplyMutation")).toHaveLength(0);
  });

  it("Ctrl+Z pressed again before the preview arrived still adds a step: three quick presses preview three steps", async () => {
    stack = [step(3, "DEMO-3", [{ field: "priority", text: "priority P3 -> P4" }]), ...stack];
    mount();
    ctrlZ();
    ctrlZ();
    ctrlZ();
    expect(await screen.findByText("priority P1 -> P2")).toBeTruthy();
    await waitFor(() => expect(document.querySelectorAll("[role=dialog] section")).toHaveLength(3));
  });

  it("a held Ctrl+Z (key repeat) adds no step; quick presses stop at the hub's 50 steps", async () => {
    stack = Array.from({ length: 60 }, (_, i) => step(60 - i, `DEMO-${60 - i}`, [{ field: "priority", text: `priority step ${60 - i}` }]));
    mount();
    ctrlZ();
    await screen.findByText("priority step 60");
    act(() => {
      fireEvent.keyDown(window, { key: "z", code: "KeyZ", ctrlKey: true, repeat: true });
    });
    await pastWindow(20);
    expect(hub.named("useUndoPreviewQuery")).toHaveLength(1);
    for (let i = 0; i < 55; i++) ctrlZ();
    await waitFor(() => expect(document.querySelectorAll("[role=dialog] section")).toHaveLength(50));
    const asked = hub.named("useUndoPreviewQuery").map((q) => Number((q.variables as { steps: number }).steps));
    expect(Math.max(...asked)).toBe(50);
  });

  it("a failed preview of one more step keeps the open dialog's count: the next Ctrl+Z asks for that step again", async () => {
    let fail = false;
    hub = fakeHub({ useUndoPreviewQuery: (v) => (fail && Number(v.steps) === 2 ? { errors: [{ message: "hub busy" }] } : preview(v)), useUndoApplyMutation: (v) => applyAnswer(v) });
    render(<UndoHost />, { wrapper: hub.wrapper });
    ctrlZ();
    await screen.findByText("priority P2 -> P3");
    fail = true;
    ctrlZ();
    await waitFor(() => expect(toasts.get().some((x) => x.title === "Undo failed")).toBe(true));
    expect(screen.getByText("priority P2 -> P3")).toBeTruthy();
    fail = false;
    ctrlZ();
    await waitFor(() => expect(hub.named("useUndoPreviewQuery")).toHaveLength(3));
    expect((hub.named("useUndoPreviewQuery")[2]!.variables as { steps: number }).steps).toBe(2);
  });

  it("the preview takes the focus on its Undo button (Enter there applies, as the button says); the window is the conflict size only with a conflict", async () => {
    mount();
    ctrlZ();
    await screen.findByText("priority P2 -> P3");
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("button", { name: /^Undo/ })));
    expect(document.querySelector(".ah-conflict-dialog")).toBeNull();
    act(() => {
      fireEvent.keyDown(document.activeElement!, { key: "Escape", code: "Escape" });
    });
    await waitFor(() => expect(screen.queryByText("priority P2 -> P3")).toBeNull());
    stack = [step(3, "DEMO-3", [{ field: "priority", text: "priority P2 -> P3", conflict: true }])];
    ctrlZ();
    await screen.findByText("Undo this too");
    expect(document.querySelector(".ah-conflict-dialog")).not.toBeNull();
    const dialog = document.querySelector("[role=dialog]")!;
    expect(dialog.textContent).not.toContain("2026-10-22T10:05:00Z");
    expect(dialog.textContent).toMatch(/22\.10\.2026 \d\d:05/);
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

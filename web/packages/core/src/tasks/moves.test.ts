import { describe, expect, it } from "vitest";
import { en } from "../i18n/en";
import { boardColumn, canMove, canMoveAll, moveMessage } from "./moves";

const open = { status: "open", stored: "open", isBlocked: false } as const;
const started = { status: "in_progress", stored: "in_progress", isBlocked: false } as const;
const blockedOpen = { status: "blocked", stored: "open", isBlocked: true } as const;
const blockedStarted = { status: "blocked", stored: "in_progress", isBlocked: true } as const;

describe("canMove", () => {
  it("nothing goes into blocked", () => {
    expect(canMove(open, "blocked")).toEqual({ ok: false, reason: "blockedTarget" });
    expect(canMove(blockedOpen, "blocked")).toEqual({ ok: false, reason: "blockedTarget" });
  });
  it("a blocked task cannot be closed or reopened", () => {
    expect(canMove(blockedOpen, "done")).toEqual({ ok: false, reason: "blockedToDone" });
    expect(canMove(blockedStarted, "done")).toEqual({ ok: false, reason: "blockedToDone" });
    expect(canMove(blockedStarted, "open")).toEqual({ ok: false, reason: "blockedToOpen" });
  });
  it("starting a blocked task asks first", () => expect(canMove(blockedOpen, "in_progress")).toEqual({ ok: "confirm", reason: "startBlocked" }));
  it("a started blocked task is already in progress", () => expect(canMove(blockedStarted, "in_progress")).toEqual({ ok: false, reason: "same" }));
  it("the status it has is no move", () => expect(canMove(open, "open")).toEqual({ ok: false, reason: "same" }));
  it("a blocked open task dragged to open says why, never a silent same", () => expect(canMove(blockedOpen, "open")).toEqual({ ok: false, reason: "blockedToOpen" }));
  it("deferring asks for a date", () => {
    expect(canMove(open, "deferred")).toEqual({ ok: "date" });
    expect(canMove(blockedOpen, "deferred")).toEqual({ ok: "date" });
  });
  it("other moves go", () => {
    expect(canMove(open, "in_progress")).toEqual({ ok: true });
    expect(canMove(started, "done")).toEqual({ ok: true });
    expect(canMove(started, "open")).toEqual({ ok: true });
    expect(canMove(blockedOpen, "dropped")).toEqual({ ok: true });
    expect(canMove(blockedStarted, "waiting")).toEqual({ ok: true });
  });
  it("bulk splits what is refused", () => {
    const r = canMoveAll([open, blockedOpen], "done");
    expect(r.ok).toEqual([open]);
    expect(r.refused).toHaveLength(1);
    expect(r.refused[0]).toEqual({ task: blockedOpen, check: { ok: false, reason: "blockedToDone" } });
  });
  it("bulk keeps what asks first, and the caller's own type", () => {
    const rows = [
      { ...blockedOpen, id: "DM-1" },
      { ...open, id: "DM-2" },
    ];
    const r = canMoveAll(rows, "in_progress");
    expect(r.ok.map((x) => x.id)).toEqual(["DM-1", "DM-2"]);
    expect(r.refused).toEqual([]);
  });
});

describe("boardColumn", () => {
  it("a started blocked card sits in in progress", () => expect(boardColumn(blockedStarted)).toBe("in_progress"));
  it("a blocked open card sits in blocked", () => expect(boardColumn(blockedOpen)).toBe("blocked"));
  it("others sit in their status", () => expect(boardColumn(open)).toBe("open"));
});

describe("moveMessage", () => {
  it("every reason has a catalogue string", () => {
    for (const key of Object.values(moveMessage)) expect(en[key]).toBeTruthy();
  });
  it("blockedTarget is the Board README's sentence", () => expect(en[moveMessage.blockedTarget]).toBe("Blocked comes from links: add a blocks link instead"));
});

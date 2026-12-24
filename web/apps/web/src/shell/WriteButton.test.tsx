// @vitest-environment jsdom
import { existsSync, readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlySession, setReadOnly } from "./readOnly";
import { toasts } from "./toasts";
import { WriteButton, WriteFieldSlot, WriteInboxCard, WritePriority, WriteStatus, WriteTextarea } from "./WriteButton";

const src = join(import.meta.dirname, "..");
const files = (dir: string): string[] =>
  readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = join(dir, e.name);
    if (e.isDirectory()) return e.name === "__generated__" || e.name === "design" ? [] : files(p);
    return /\.tsx?$/.test(e.name) && !/\.test\.tsx?$/.test(e.name) ? [p] : [];
  });
const rel = (f: string) => relative(src, f).replaceAll("\\", "/");
const text = (f: string) => readFileSync(join(src, f), "utf8");

/** A file reads the lock when it calls the hook or renders one of the write controls. */
const readsLock = (f: string) => /\b(useWriteLock|Write(Button|Status|Priority|FieldSlot|InboxCard|Textarea))\b/.test(text(f));

/** Writers with no control of their own, and the files whose controls start their write. */
const startedFrom: Record<string, string[]> = {
  "facts/card/useFactEdit.ts": ["facts/card/FactText.tsx"],
  "facts/dialogs/FactConflictDialog.tsx": ["facts/card/FactBanners.tsx"],
  "facts/dialogs/MergeDialog.tsx": ["facts/ImportReview.tsx"],
  "facts/dialogs/RetireDialog.tsx": ["facts/card/FactHeader.tsx"],
  "facts/dialogs/SupersedeDialog.tsx": ["facts/card/FactHeader.tsx"],
  "facts/dialogs/SwitchDialog.tsx": ["facts/DirectorySwitch.tsx"],
  "undo/useUndo.ts": ["undo/UndoHost.tsx"],
  "facts/dirs/switchRun.ts": ["facts/DirectorySwitch.tsx"],
  "settings/passkeysApi.ts": ["settings/PasskeysPage.tsx"],
  "settings/addPasskey.ts": ["settings/PasskeysPage.tsx"], // No Relay mutation: the passkey ceremony goes over /auth.
  "tasks/card/useFieldEdit.ts": ["tasks/card/FieldEditors.tsx"],
  "tasks/dialogs/AddLinkDialog.tsx": ["tasks/card/LinksPanel.tsx"],
  "tasks/dialogs/AnswerDialog.tsx": ["tasks/WaitingIsland.tsx", "tasks/card/CardHeader.tsx"],
  "tasks/dialogs/CloseDuplicateDialog.tsx": ["tasks/BulkBar.tsx", "tasks/TaskList.tsx"],
  "tasks/dialogs/NewTaskDialog.tsx": ["tasks/TaskList.tsx"],
  "tasks/useStatusChange.ts": ["tasks/TaskList.tsx", "tasks/card/CardHeader.tsx", "tasks/BulkBar.tsx", "tasks/TaskBoard.tsx"],
};

/** Writers only the choke point (`commitWrite`) stops: none. */
const chokeOnly: string[] = [];

beforeEach(() => {
  readOnlySession.set(null);
  toasts.set([]);
});
afterEach(cleanup);

const agent = () => setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 10, 12));
const sentence = "Read-only session: an agent can look, not change.";

describe("write controls in a read-only agent session", () => {
  it("every source that holds a mutation reads the lock, or starts from controls that do", () => {
    const writers = files(src)
      .map(rel)
      .filter((f) => /\bmutation \w+Mutation\b/.test(text(f)));
    expect(writers.length).toBeGreaterThan(20);
    const unlocked = writers.filter((f) => !readsLock(f) && !(f in startedFrom) && !chokeOnly.includes(f));
    expect(unlocked).toEqual([]);
    for (const [writer, from] of Object.entries(startedFrom)) {
      expect(existsSync(join(src, writer)), writer).toBe(true);
      expect(readsLock(writer), `${writer} reads the lock itself: drop it from the table`).toBe(false);
      for (const f of from) expect(readsLock(f), `${f} starts ${writer}`).toBe(true);
    }
    for (const f of chokeOnly) expect(writers, f).toContain(f);
  });

  it("the owner's session: a write button acts", () => {
    const onClick = vi.fn();
    render(<WriteButton onClick={onClick}>Add note</WriteButton>);
    const b = screen.getByRole("button", { name: "Add note" });
    expect(b.getAttribute("aria-disabled")).toBeNull();
    fireEvent.click(b);
    expect(onClick).toHaveBeenCalledTimes(1);
    expect(toasts.get()).toEqual([]);
  });

  it("locked: in place with the disabled look, still a tab stop, says why; a click gives the one info toast and nothing else", () => {
    agent();
    const onClick = vi.fn();
    render(
      <WriteButton variant="primary" small onClick={onClick}>
        Add note
      </WriteButton>,
    );
    const b = screen.getByRole<HTMLButtonElement>("button", { name: "Add note" });
    expect(b.className).toBe("ah-btn ah-btn--sm ah-btn--locked");
    expect(b.disabled).toBe(false);
    expect(b.getAttribute("aria-disabled")).toBe("true");
    expect(b.title).toBe(`Add note - ${sentence}`);
    expect(b.getAttribute("aria-description")).toBe(sentence);
    fireEvent.click(b);
    fireEvent.click(b);
    expect(onClick).not.toHaveBeenCalled();
    expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
  });

  it("locked: status and priority are plain chips, the field's Edit and the card's Answer are locked, the note field is disabled", () => {
    agent();
    const never = vi.fn();
    render(
      <>
        <WriteStatus status="open" deferUntil={null} onChange={never} />
        <WritePriority value="P1" onChange={never} />
        <WriteFieldSlot title="Description" editing onEdit={never} editor={<span>the editor</span>}>
          the text
        </WriteFieldSlot>
        <WriteInboxCard
          code="DEMO-1"
          color={1}
          work={false}
          priority="P1"
          since="06.10.2026 08:15"
          title="Keep or drop"
          question={null}
          askedBy="planner"
          askedKind="agent"
          session={null}
          selected={false}
          active={false}
          onSelect={never}
          onOpen={never}
          onAnswer={never}
        />
        <WriteTextarea label="New note" value="" onChange={never} />
      </>,
    );
    expect(document.querySelector("[aria-haspopup]")).toBeNull();
    expect(screen.queryByText("the editor")).toBeNull();
    for (const name of ["Edit", "Answer"]) {
      const b = screen.getByRole("button", { name });
      expect(b.getAttribute("aria-disabled"), name).toBe("true");
      expect(b.title, name).toBe(`${name} - ${sentence}`);
      fireEvent.click(b);
    }
    expect(never).not.toHaveBeenCalled();
    expect(screen.getByLabelText<HTMLTextAreaElement>("New note").disabled).toBe(true);
    expect(toasts.get()).toHaveLength(1);
  });
});

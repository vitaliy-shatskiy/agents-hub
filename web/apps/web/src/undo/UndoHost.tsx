import { useEffect, useRef, useState } from "react";
import { useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { useWriteLock } from "../shell/readOnly";
import { toast } from "../shell/toasts";
import type { ConflictChoice } from "../ui/ConflictField";
import { UndoPreviewDialog } from "./UndoPreviewDialog";
import { onControl, undoKey, type UndoDirection } from "./undoKeys";
import { applyUndo, lineKey, readPreview, type ApplyFailure, type UndoPreview } from "./useUndo";

/** The hub refuses a preview of more steps (`MaxUndoSteps`). */
const maxSteps = 50;

interface Open {
  direction: UndoDirection;
  steps: number;
  preview: UndoPreview;
}

/** Ctrl+Z (Ctrl+Shift+Z, Ctrl+Y: redo) opens the preview of the newest step, the same key again adds the next one,
 * Enter applies. In a read-only session the key writes nothing. */
export function UndoHost() {
  const env = useRelayEnvironment();
  const lock = useWriteLock();
  const [open, setOpen] = useState<Open | null>(null);
  const [choices, setChoices] = useState<Record<string, ConflictChoice>>({});
  const [busy, setBusy] = useState(false);
  // Set at the key, so a press before the last preview arrived still adds one, and a late answer for fewer steps is
  // dropped.
  const asked = useRef<{ direction: UndoDirection; steps: number } | null>(null);
  const live = useRef({ open, choices, busy, lock });
  live.current = { open, choices, busy, lock };

  const stillAsked = (direction: UndoDirection, steps: number) => asked.current?.direction === direction && asked.current.steps === steps;

  const show = async (direction: UndoDirection, steps: number) => {
    try {
      const preview = await readPreview(env, direction, steps);
      if (!stillAsked(direction, steps)) return;
      if (preview.steps.length === 0) {
        asked.current = null;
        setOpen(null);
        toast({ tone: "info", title: t(direction === "undo" ? "undo.nothing.undo" : "undo.nothing.redo"), text: t("undo.nothingText") });
        return;
      }
      setOpen({ direction, steps, preview });
    } catch (e) {
      if (!stillAsked(direction, steps)) return;
      // An open dialog keeps its steps, so a refresh after a failed apply is not dropped.
      const shown = live.current.open;
      asked.current = shown ? { direction: shown.direction, steps: shown.steps } : null;
      toast({ tone: "error", title: t("undo.failedTitle"), text: t("undo.failed", { reason: e instanceof Error ? e.message : String(e) }) });
    }
  };

  const apply = async () => {
    const cur = live.current;
    if (!cur.open || cur.busy) return;
    const { direction, preview, steps } = cur.open;
    const confirmed = new Set(
      Object.entries(cur.choices)
        .filter(([, c]) => c === "mine")
        .map(([k]) => k),
    );
    setBusy(true);
    try {
      const r = await applyUndo(env, direction, preview.steps, confirmed);
      asked.current = null;
      setOpen(null);
      setChoices({});
      const done = t(direction === "undo" ? "undo.done.undo" : "undo.done.redo", { n: r.reverted });
      toast({ tone: "success", title: t(direction === "undo" ? "undo.title.undo" : "undo.title.redo"), text: r.kept > 0 ? t("undo.doneKept", { done, kept: r.kept }) : done });
    } catch (e) {
      const f = e as ApplyFailure;
      if (f.kind === "stackChanged" || f.kind === "stale") {
        toast({ tone: "info", title: t(direction === "undo" ? "undo.title.undo" : "undo.title.redo"), text: t(f.kind === "stale" ? "undo.stale" : "undo.stackChanged") });
        await show(direction, steps);
      } else toast({ tone: "error", title: t("undo.failedTitle"), text: t("undo.failed", { reason: f.kind === "failed" ? f.reason : String(e) }) });
    } finally {
      setBusy(false);
    }
  };

  const handlers = useRef({ show, apply });
  handlers.current = { show, apply };

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const cur = live.current.open;
      if (cur && e.key === "Enter" && !e.ctrlKey && !e.metaKey && !e.altKey && !e.shiftKey && !onControl(e.target)) {
        e.preventDefault();
        e.stopPropagation();
        void handlers.current.apply();
        return;
      }
      const dir = undoKey(e);
      if (!dir) return;
      e.preventDefault();
      e.stopPropagation();
      // A held key repeats: one press is one step.
      if (e.repeat) return;
      if (live.current.lock.locked) {
        live.current.lock.tried();
        return;
      }
      const want = asked.current;
      if (!want) {
        asked.current = { direction: dir, steps: 1 };
        void handlers.current.show(dir, 1);
      } else if (want.direction === dir && want.steps < maxSteps && !(cur && cur.steps === want.steps && !cur.preview.more)) {
        asked.current = { direction: dir, steps: want.steps + 1 };
        void handlers.current.show(dir, want.steps + 1);
      }
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, []);

  if (!open) return null;
  return (
    <UndoPreviewDialog
      direction={open.direction}
      preview={open.preview}
      choices={choices}
      busy={busy}
      onChoice={(line, c) => setChoices((x) => ({ ...x, [lineKey(line)]: c }))}
      onApply={() => void apply()}
      onClose={() => {
        asked.current = null;
        setOpen(null);
        setChoices({});
      }}
    />
  );
}

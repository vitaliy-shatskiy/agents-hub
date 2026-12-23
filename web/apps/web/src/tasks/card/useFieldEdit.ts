import { useCallback, useEffect, useRef, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { HttpError } from "@agentshub/core/relay/environment";
import type { SaveConflict } from "@agentshub/core/session/saves";
import { fieldConflict } from "@agentshub/core/tasks/conflict";
import { saves } from "../../state";
import { pinTab } from "../tabs";
import type { ProvenanceProps } from "../../ui/Note";
import type { useFieldEditUpdateMutation, TaskField } from "./__generated__/useFieldEditUpdateMutation.graphql";
import { fieldEdits, type Reopened } from "./fieldEdits";
import { commit, isConflict, provenanceOf, readTask, reasonOf, type FreshTask } from "./writes";

export type CardField = "title" | "description" | "design" | "acceptance" | "deferUntil" | "dueAt" | "priority";

/** The title and the priority cannot be emptied. */
const clearOf: Record<Exclude<CardField, "title" | "priority">, TaskField> = {
  description: "DESCRIPTION",
  design: "DESIGN",
  acceptance: "ACCEPTANCE",
  deferUntil: "DEFER_UNTIL",
  dueAt: "DUE_AT",
};
const isDate = (f: CardField) => f === "deferUntil" || f === "dueAt";

/** A date compares as its instant, so "...00Z" and "...00.000Z" are one value. */
export function canon(field: CardField, v: string | null): string | null {
  if (v === null || !isDate(field)) return v;
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? v : d.toISOString();
}

const updateMutation = graphql`
  mutation useFieldEditUpdateMutation($id: ID!, $revision: Long!, $patch: TaskPatchInput!) {
    updateTask(id: $id, revision: $revision, patch: $patch) {
      id
      revision
      updatedAt
      title
      description
      design
      acceptance
      deferUntil
      dueAt
      priority
      stats {
        lastChange {
          at
          agent
          session
          account
          model
        }
        versions
      }
    }
  }
`;

const patchOf = (field: CardField, value: string | null) => (value === null && field !== "title" && field !== "priority" ? { clear: [clearOf[field]] } : { [field]: value });

/** Only reports a conflict (D120): on CONFLICT it reads the task again and returns `fieldConflict(base, mine,
 * theirs)`. */
export function sendField(env: IEnvironment, o: { taskId: string; field: CardField; base: string | null; mine: string | null; revision: number; onReopen: (r: Reopened) => void }): Promise<void | SaveConflict> {
  const attempt = async (revision: number): Promise<void | SaveConflict> => {
    try {
      await commit<useFieldEditUpdateMutation>(env, updateMutation, { id: o.taskId, revision, patch: patchOf(o.field, o.mine) });
      return;
    } catch (e) {
      if (!isConflict(e)) throw e;
    }
    const now: FreshTask = await readTask(env, o.taskId);
    const theirs = now[o.field] ?? null;
    const outcome = fieldConflict(canon(o.field, o.base), canon(o.field, o.mine), canon(o.field, theirs));
    return {
      outcome,
      resend: () => attempt(now.revision),
      reopen: () => o.onReopen({ mine: o.mine, theirs, by: provenanceOf(now.stats.lastChange), base: o.base, revision: now.revision }),
    };
  };
  return attempt(o.revision);
}

export type SaveOutcome = "sent" | "waiting" | "reopened" | "cleared" | "invalid";

/** A 401 keeps the Save waiting for sign-in; the sign-in toast names a reopened one. */
export async function saveField(
  env: IEnvironment,
  o: { taskId: string; field: CardField; label: string; base: string | null; mine: string | null; revision: number; onReopen: (r: Reopened) => void },
): Promise<"sent" | "waiting" | "reopened" | "cleared"> {
  const { taskId: id, field: name } = o;
  const done = (p: Promise<void | SaveConflict>): Promise<void | SaveConflict> =>
    p.then(
      (r) => {
        if (!r || r.outcome === "nothing") fieldEdits.setWaiting(id, name, false);
        return r;
      },
      (e: unknown) => {
        if (!(e instanceof HttpError && e.status === 401)) fieldEdits.setWaiting(id, name, false);
        throw e;
      },
    );
  const onReopen = (r: Reopened) => {
    fieldEdits.setWaiting(id, name, false);
    o.onReopen(r);
  };
  const send = () => done(sendField(env, { taskId: id, field: name, base: o.base, mine: o.mine, revision: o.revision, onReopen })).then((r) => (r && r.outcome === "resend" ? { ...r, resend: () => done(r.resend()) } : r));
  const r = await saves.save({ label: o.label, send });
  if (r === "waiting") fieldEdits.setWaiting(id, name, true);
  return r;
}

export interface FieldEditOptions {
  taskId: string;
  field: CardField;
  label: string;
  /** The value stored now; the editor keeps the one it opened on. */
  base: string | null;
  revision: number;
  by: ProvenanceProps;
  code?: string;
  show?: (value: string | null) => string;
  /** Throws with the sentence to show when the text is not a value. Empty text = null. */
  parse?: (draft: string) => string | null;
}

export interface FieldEdit {
  draft: string | null;
  setDraft: (v: string | null) => void;
  editing: boolean;
  start: () => void;
  cancel: () => void;
  /** "reopened": a conflict reopened the editor; "cleared": the session was replaced in flight; "invalid": nothing
   * was sent. */
  save: () => Promise<SaveOutcome>;
  notice: { theirs: string | null; by: ProvenanceProps } | null;
  keepMine: (text?: string) => Promise<void>;
  takeTheirs: () => void;
  review: () => void;
  reviewing: boolean;
  endReview: () => void;
  busy: boolean;
  foot: { tone: "warning" | "error"; text: string } | null;
  mine: string | null;
  invalid: string | null;
}

const identity = (v: string | null) => v ?? "";
const asValue = (d: string) => (d === "" ? null : d);

/** Holds the value and revision it opened on, registers with `saves.open` while open (D120), raises the conflict
 * notice when the stored value moves away from them and the draft, and saves through the save queue. */
export function useFieldEdit(o: FieldEditOptions): FieldEdit {
  const env = useRelayEnvironment();
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState<string | null>(null);
  const [opened, setOpened] = useState<{ base: string | null; revision: number } | null>(null);
  const [reopened, setReopened] = useState<{ theirs: string | null; by: ProvenanceProps } | null>(null);
  const [reviewing, setReviewing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [foot, setFoot] = useState<FieldEdit["foot"]>(null);
  const latest = useRef(o);
  latest.current = o;
  const showOf = (v: string | null) => (latest.current.show ?? identity)(v);
  const registration = useRef<(() => void) | null>(null);

  const register = useCallback((on: boolean) => {
    registration.current?.();
    registration.current = on ? saves.open(latest.current.label) : null;
  }, []);
  useEffect(() => () => registration.current?.(), []);

  const close = useCallback(() => {
    setEditing(false);
    setDraft(null);
    setOpened(null);
    setReopened(null);
    setReviewing(false);
    setFoot(null);
    register(false);
  }, [register]);

  const { taskId, field } = o;
  useEffect(
    () =>
      fieldEdits.on(taskId, field, (r) => {
        setEditing(true);
        setDraft(showOf(r.mine));
        setOpened({ base: r.base !== undefined ? r.base : r.theirs, revision: r.revision ?? latest.current.revision });
        setReopened({ theirs: r.theirs, by: r.by });
        setReviewing(false);
        setFoot({ tone: "warning", text: t("tasksCard.edit.notSaved") });
        register(true);
      }),
    [taskId, field, register],
  );

  let mine: string | null = null;
  let invalid: string | null = null;
  if (editing) {
    try {
      mine = (o.parse ?? asValue)(draft ?? "");
    } catch (e) {
      invalid = e instanceof Error ? e.message : String(e);
    }
  }

  let notice: FieldEdit["notice"] = reopened;
  if (!notice && editing && opened && invalid === null && canon(field, o.base) !== canon(field, opened.base))
    if (fieldConflict(canon(field, opened.base), canon(field, mine), canon(field, o.base)) === "conflict") notice = { theirs: o.base, by: o.by };

  const start = useCallback(() => {
    if (editing) return;
    const cur = latest.current;
    setEditing(true);
    setDraft(showOf(cur.base));
    setOpened({ base: cur.base, revision: cur.revision });
    setFoot(null);
    register(true);
    if (cur.code) pinTab(cur.code);
  }, [editing, register]); // showOf reads the latest options through the ref, so it is no dependency.

  const saveAgainst = useCallback(
    async (at: { base: string | null; revision: number }, value: string | null): Promise<SaveOutcome> => {
      const cur = latest.current;
      if (canon(cur.field, value) === canon(cur.field, at.base) && canon(cur.field, value) === canon(cur.field, cur.base)) {
        close();
        return "sent";
      }
      const { taskId: id, field: name, label } = cur;
      setBusy(true);
      setFoot(null);
      try {
        const r = await saveField(env, { taskId: id, field: name, label, base: at.base, mine: value, revision: at.revision, onReopen: (o) => fieldEdits.reopen(id, name, o) });
        if (r === "sent" || r === "waiting") close();
        return r;
      } catch (e) {
        setFoot({ tone: "error", text: t("tasksCard.edit.failed", { reason: reasonOf(e) }) });
        throw e;
      } finally {
        setBusy(false);
      }
    },
    [env, close],
  );

  const save = useCallback(async (): Promise<SaveOutcome> => {
    if (!editing || !opened) return "cleared";
    if (invalid !== null) {
      setFoot({ tone: "error", text: invalid });
      return "invalid";
    }
    return saveAgainst(opened, mine);
  }, [editing, opened, invalid, mine, saveAgainst]);

  const keepMine = useCallback(
    async (text?: string) => {
      if (!editing) return;
      const cur = latest.current;
      let value = mine;
      if (text !== undefined) {
        setDraft(text);
        try {
          value = (cur.parse ?? asValue)(text);
        } catch (e) {
          setFoot({ tone: "error", text: e instanceof Error ? e.message : String(e) });
          return;
        }
      } else if (invalid !== null) return;
      // The draft against what is stored now: theirs was seen and is overwritten on purpose.
      const at = { base: cur.base, revision: Math.max(cur.revision, opened?.revision ?? 0) };
      setOpened(at);
      setReopened(null);
      setReviewing(false);
      await saveAgainst(at, value).catch(() => undefined);
    },
    [editing, invalid, mine, opened, saveAgainst],
  );

  return {
    draft: editing ? draft : null,
    setDraft: (v) => setDraft(v),
    editing,
    start,
    cancel: close,
    save,
    notice,
    keepMine,
    takeTheirs: close,
    review: () => setReviewing(true),
    reviewing,
    endReview: () => setReviewing(false),
    busy,
    foot,
    mine,
    invalid,
  };
}

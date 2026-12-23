import { useCallback, useEffect, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { HttpError } from "@agentshub/core/relay/environment";
import type { SaveConflict } from "@agentshub/core/session/saves";
import { fieldConflict, type FieldOutcome } from "@agentshub/core/tasks/conflict";
import { toast } from "../../shell/toasts";
import { saves } from "../../state";
import { fieldEdits, type Reopened } from "../../tasks/card/fieldEdits";
import { commit, isConflict, provenanceOf, reasonOf, WriteError } from "../../tasks/card/writes";
import type { ProvenanceProps } from "../../ui/Note";
import { factTabs, pinFactTab } from "../tabs";
import type { useFactEditFactQuery, useFactEditFactQuery$data } from "./__generated__/useFactEditFactQuery.graphql";
import type { useFactEditUpdateMutation } from "./__generated__/useFactEditUpdateMutation.graphql";

export type FactScope = { project?: string; org?: string };

export interface FactWords {
  text: string;
  why: string | null;
  how: string | null;
}

const fields = ["text", "why", "how"] as const;
type Field = (typeof fields)[number];

export const maxLines = 3;
export const linesOf = (text: string) => text.split("\n").length;

const factQuery = graphql`
  query useFactEditFactQuery($displayId: String!, $scope: FactScopeInput!) {
    fact(displayId: $displayId, scope: $scope) {
      id
      revision
      text
      why
      howToApply
      validTo
      chain(cap: 20) {
        newer {
          id
          displayId
          text
          validTo
        }
      }
      lastChange: history(first: 1) {
        edges {
          node {
            by {
              at
              agent
              session
              account
              model
            }
          }
        }
      }
      ...FactCard_fact
    }
  }
`;

const updateMutation = graphql`
  mutation useFactEditUpdateMutation($id: ID!, $revision: Long!, $patch: FactPatchInput!, $scope: FactScopeInput!) {
    updateFact(id: $id, revision: $revision, patch: $patch, scope: $scope) {
      fact {
        id
        displayId
        ...FactCard_fact
      }
      superseded {
        id
        displayId
        ...FactCard_fact
      }
    }
  }
`;

export type FreshFact = NonNullable<useFactEditFactQuery$data["fact"]>;

export async function readFact(env: IEnvironment, displayId: string, scope: FactScope): Promise<FreshFact> {
  const d = await fetchQuery<useFactEditFactQuery>(env, factQuery, { displayId, scope }, { fetchPolicy: "network-only" }).toPromise();
  if (!d?.fact) throw new Error(t("facts.card.missing", { id: displayId }));
  return d.fact;
}

/** A new wording supersedes the fact and closes it out (MemoryService.UpdateFactAsync). The live successor of a
 * closed-out fact, else null. */
export function successorIn(f: { chain: { newer: readonly { displayId: string; text: string; validTo?: string | null }[] } }): { displayId: string; text: string } | null {
  // The last still-valid fact of the chain, as FactMutations.SuccessorAsync names it.
  const live = [...f.chain.newer].reverse().find((x) => x.validTo == null);
  return live ? { displayId: live.displayId, text: live.text } : null;
}

export const closedOut = (f: { validTo?: string | null; chain: { newer: readonly unknown[] } }) => f.validTo != null || f.chain.newer.length > 0;

export const wordsOf = (f: { text: string; why?: string | null; howToApply?: string | null }): FactWords => ({ text: f.text, why: f.why ?? null, how: f.howToApply ?? null });
export const sameWords = (a: FactWords, b: FactWords) => fields.every((f) => a[f] === b[f]);

export function lastBy(f: { lastChange: { edges: readonly { node: { by: { at: string; agent?: string | null; session?: string | null; account?: string | null; model?: string | null } } }[] } }): ProvenanceProps {
  const by = f.lastChange.edges[0]?.node.by;
  return by ? provenanceOf(by) : { who: "owner", kind: "owner" };
}

export function successorOf(e: unknown): string | null {
  // Relay hands GraphQL errors without data to onError, with data to onCompleted.
  const errors = e instanceof WriteError ? e.errors : (((e as { source?: { errors?: unknown } } | null)?.source?.errors as WriteError["errors"] | undefined) ?? []);
  for (const x of errors) {
    const s = (x.extensions as { successor?: unknown } | undefined)?.successor;
    if (typeof s === "string") return s;
  }
  return null;
}

/** A supersede moves the open tab to the new id in the same place, pinned (D150). */
export function followFact(from: string, to: string): void {
  const s = factTabs.get();
  const open = s.open.some((x) => x.id === to) ? s.open.filter((x) => x.id !== from) : s.open.map((x) => (x.id === from ? { id: to, preview: false } : x));
  factTabs.set({ open, active: s.active === from ? to : s.active });
}

export function superseded(tab: string, to: string, old: string = tab): void {
  if (tab === to) return;
  followFact(tab, to);
  toast({ tone: "success", title: t("facts.card.supersede"), text: t("facts.card.superseded", { old, id: to }) });
}

const patchOf = (mine: FactWords, only: readonly Field[]) => {
  const p: { text?: string; why?: string; howToApply?: string } = {};
  for (const f of only) {
    if (f === "text") p.text = mine.text;
    else if (f === "why") p.why = mine.why ?? "";
    else p.howToApply = mine.how ?? "";
  }
  return p;
};

interface Packed {
  mine: FactWords;
  theirs: FactWords;
  base: FactWords;
  by: ProvenanceProps;
  successor: { displayId: string; text: string } | null;
  revision: number;
}
const pack = (p: Packed): Reopened => ({ mine: JSON.stringify(p.mine), theirs: JSON.stringify({ words: p.theirs, successor: p.successor }), base: JSON.stringify(p.base), by: p.by, revision: p.revision });
const unpack = (r: Reopened): Packed => {
  const theirs = JSON.parse(r.theirs ?? "null") as { words: FactWords; successor: Packed["successor"] };
  return { mine: JSON.parse(r.mine ?? "null") as FactWords, theirs: theirs.words, successor: theirs.successor, base: JSON.parse(r.base ?? "null") as FactWords, by: r.by, revision: r.revision ?? 0 };
};
/** Only the changed fields are sent, so an untouched one keeps what is stored. */
const changedFields = (mine: FactWords, opened: FactWords) => fields.filter((f) => mine[f] !== opened[f]);
const slot = "words";

interface SendOptions {
  factId: string;
  displayId: string;
  tab: string;
  scope: FactScope;
  base: FactWords;
  /** Sent although unchanged: picked as "mine" in Review. */
  force?: readonly Field[];
  mine: FactWords;
  revision: number;
  onReopen: (p: Packed) => void;
}

/** A CONFLICT is only reported (D120): the fact is read again, then the fields their write left alone are resent,
 * or nothing, or the editor reopens. A CONFLICT naming a successor always reopens. */
export function sendWords(env: IEnvironment, o: SendOptions): Promise<void | SaveConflict> {
  const attempt = async (revision: number, only: readonly Field[]): Promise<void | SaveConflict> => {
    let named: string | null;
    try {
      const r = await commit<useFactEditUpdateMutation>(env, updateMutation, { id: o.factId, revision, patch: patchOf(o.mine, only), scope: o.scope });
      if (r.updateFact.superseded) superseded(o.tab, r.updateFact.fact.displayId, o.displayId);
      else if (o.tab !== o.displayId) followFact(o.tab, o.displayId);
      return;
    } catch (e) {
      if (!isConflict(e)) throw e;
      named = successorOf(e);
    }
    const now = await readFact(env, o.displayId, o.scope);
    // Closed out meanwhile: a field-by-field resend would write onto a dead fact.
    const live = successorIn(now);
    const successor = live ?? (named ? { displayId: named, text: "" } : null);
    const theirs = wordsOf(now);
    // A field picked as mine in Review is kept on a resend.
    const outcomes = new Map<Field, FieldOutcome>(only.map((f) => [f, o.force?.includes(f) ? "resend" : fieldConflict(o.base[f], o.mine[f], theirs[f])]));
    const any = (x: FieldOutcome) => [...outcomes.values()].includes(x);
    const outcome: FieldOutcome = successor !== null || closedOut(now) || any("conflict") ? "conflict" : any("resend") ? "resend" : "nothing";
    return {
      outcome,
      resend: () =>
        attempt(
          now.revision,
          only.filter((f) => outcomes.get(f) === "resend"),
        ),
      reopen: () => o.onReopen({ mine: o.mine, theirs, base: o.base, by: lastBy(now), successor, revision: now.revision }),
    };
  };
  return attempt(o.revision, [...new Set([...changedFields(o.mine, o.base), ...(o.force ?? [])])]);
}

export interface FactEditOptions {
  factId: string;
  displayId: string;
  /** The words stored now; the editor keeps the ones it opened on. */
  base: FactWords;
  revision: number;
  /** A text write names the scope, so the work view cannot write a personal fact by mistake. */
  scope: FactScope;
  by: ProvenanceProps;
  successor: { displayId: string; text: string } | null;
}

export interface FactEditNotice {
  theirs: string | null;
  by: ProvenanceProps;
  successor: string | null;
  successorText: string | null;
  words: FactWords;
}

/** Holds the words and revision it opened on, registers with `saves.open` while open (D120) and raises the
 * conflict notice when the stored words move under it. */
export function useFactEdit(o: FactEditOptions) {
  const env = useRelayEnvironment();
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState<FactWords | null>(null);
  const [opened, setOpened] = useState<{ base: FactWords; revision: number } | null>(null);
  const [reopened, setReopened] = useState<FactEditNotice | null>(null);
  const [reviewing, setReviewing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [foot, setFoot] = useState<{ tone: "warning" | "error"; text: string } | null>(null);
  const latest = useRef(o);
  latest.current = o;
  const registration = useRef<(() => void) | null>(null);
  const register = useCallback((on: boolean) => {
    registration.current?.();
    registration.current = on ? saves.open(t("facts.card.textOf", { id: latest.current.displayId })) : null;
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

  // A queued Save that met CONFLICT reopens the editor with the draft and the notice (D120).
  const { factId } = o;
  useEffect(
    () =>
      fieldEdits.on(factId, slot, (r) => {
        const p = unpack(r);
        setEditing(true);
        setDraft(p.mine);
        setOpened({ base: p.base, revision: p.revision });
        setReopened({ theirs: p.theirs.text, by: p.by, successor: p.successor?.displayId ?? null, successorText: p.successor?.text || null, words: p.theirs });
        setReviewing(false);
        setFoot({ tone: "warning", text: t("tasksCard.edit.notSaved") });
        register(true);
      }),
    [factId, register],
  );

  const lines = draft ? linesOf(draft.text) : 0;
  const tooLong = lines > maxLines;
  const empty = draft !== null && draft.text.trim() === "";

  let notice: FactEditNotice | null = reopened;
  if (!notice && editing && o.successor) notice = { theirs: o.successor.text, by: o.by, successor: o.successor.displayId, successorText: o.successor.text, words: o.base };
  if (!notice && editing && opened && draft && !sameWords(opened.base, o.base))
    if (fields.some((f) => fieldConflict(opened.base[f], draft[f], o.base[f]) === "conflict")) notice = { theirs: o.base.text, by: o.by, successor: null, successorText: null, words: o.base };

  const start = useCallback(() => {
    if (editing) return;
    const cur = latest.current;
    setEditing(true);
    setDraft(cur.base);
    setOpened({ base: cur.base, revision: cur.revision });
    setFoot(null);
    register(true);
    pinFactTab(cur.displayId);
  }, [editing, register]);

  const saveAgainst = useCallback(
    async (at: { base: FactWords; revision: number }, mine: FactWords, target?: { factId: string; displayId: string }, force: readonly Field[] = []): Promise<"sent" | "waiting" | "conflict" | "cleared"> => {
      const cur = latest.current;
      const id = target?.factId ?? cur.factId;
      const displayId = target?.displayId ?? cur.displayId;
      if (sameWords(mine, at.base) && force.length === 0) {
        close();
        return "sent";
      }
      setBusy(true);
      setFoot(null);
      const done = (p: Promise<void | SaveConflict>): Promise<void | SaveConflict> =>
        p.then(
          (r) => {
            if (!r || r.outcome === "nothing") fieldEdits.setWaiting(cur.factId, slot, false);
            return r;
          },
          (e: unknown) => {
            if (!(e instanceof HttpError && e.status === 401)) fieldEdits.setWaiting(cur.factId, slot, false);
            throw e;
          },
        );
      const onReopen = (p: Packed) => fieldEdits.reopen(cur.factId, slot, pack(p));
      const send = () =>
        done(sendWords(env, { factId: id, displayId, tab: cur.displayId, scope: cur.scope, base: at.base, force, mine, revision: at.revision, onReopen })).then((r) =>
          r && r.outcome === "resend" ? { ...r, resend: () => done(r.resend()) } : r,
        );
      try {
        const r = await saves.save({ label: t("facts.card.textOf", { id: cur.displayId }), send });
        if (r === "waiting") fieldEdits.setWaiting(cur.factId, slot, true);
        if (r === "sent" || r === "waiting") close();
        return r === "reopened" ? "conflict" : r;
      } catch (e) {
        setFoot({ tone: "error", text: t("tasksCard.edit.failed", { reason: reasonOf(e) }) });
        throw e;
      } finally {
        setBusy(false);
      }
    },
    [env, close],
  );

  const save = useCallback(async () => {
    if (!editing || !opened || !draft) return "cleared" as const;
    if (tooLong || empty) {
      setFoot({ tone: "error", text: t(tooLong ? "facts.card.tooLong" : "facts.card.empty") });
      return "cleared" as const;
    }
    return saveAgainst(opened, draft);
  }, [editing, opened, draft, tooLong, empty, saveAgainst]);

  /** Sends only the fields the user changed; if the fact was reworded meanwhile they go to its live successor. */
  const keepMine = useCallback(
    async (words?: FactWords, picked: readonly Field[] = []) => {
      if (!editing || !draft) return;
      const cur = latest.current;
      const value = words ?? draft;
      if (words) setDraft(words);
      if (linesOf(value.text) > maxLines) return;
      const successor = notice?.successor ?? null;
      setReopened(null);
      setReviewing(false);
      try {
        const base = opened?.base ?? cur.base;
        if (successor) {
          const next = await readFact(env, successor, cur.scope);
          const at = { base, revision: next.revision };
          setOpened(at);
          await saveAgainst(at, value, { factId: next.id, displayId: successor }, picked);
          return;
        }
        const at = { base, revision: Math.max(cur.revision, opened?.revision ?? 0) };
        setOpened(at);
        await saveAgainst(at, value, undefined, picked);
      } catch (e) {
        setFoot({ tone: "error", text: t("tasksCard.edit.failed", { reason: reasonOf(e) }) });
      }
    },
    [editing, draft, notice, opened, env, saveAgainst],
  );

  return {
    draft: editing ? draft : null,
    set: (d: FactWords) => setDraft(d),
    editing,
    start,
    cancel: close,
    lines,
    tooLong,
    empty,
    save,
    notice,
    keepMine,
    takeTheirs: close,
    review: () => setReviewing(true),
    reviewing,
    endReview: () => setReviewing(false),
    busy,
    foot,
  };
}

export type FactEdit = ReturnType<typeof useFactEdit>;

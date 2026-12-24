import { WriteFieldSlot } from "../../shell/WriteButton";
import { useEffect, useState, type KeyboardEvent, type MutableRefObject } from "react";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { session, useStore } from "../../state";
import { fieldEdits, waitingFields } from "../../tasks/card/fieldEdits";
import { Button } from "../../ui/Button";
import { ConflictField, type ConflictChoice } from "../../ui/ConflictField";
import { Dialog } from "../../ui/Dialog";
import { FieldSlot, Prose, Textarea } from "../../ui/FieldSlot";
import type { ProvenanceProps } from "../../ui/Note";
import { InlineStatus } from "../../ui/ui";
import { openCard, openFact } from "../tabs";
import type { FactCard_fact$data } from "./__generated__/FactCard_fact.graphql";
import type { FactLock } from "./FactBanners";
import { FactConflictNotice } from "./FactConflictNotice";
import { maxLines, successorIn, useFactEdit, type FactEdit, type FactScope, type FactWords } from "./useFactEdit";

type Fact = FactCard_fact$data;
const you = (): ProvenanceProps => ({ who: t("tasksCard.you"), kind: "owner" });
const asText = (v: string) => (v === "" ? null : v);

const fieldNames = { text: "facts.card.text", why: "facts.card.why", how: "facts.card.how" } as const;
type Field = keyof typeof fieldNames;

function ReviewDialog({ edit, mine, theirs, theirsBy, displayId }: { edit: FactEdit; mine: FactWords; theirs: FactWords; theirsBy: ProvenanceProps; displayId: string }) {
  const changed = (Object.keys(fieldNames) as Field[]).filter((f) => mine[f] !== theirs[f]);
  const [choice, setChoice] = useState<Partial<Record<Field, ConflictChoice>>>({});
  const [merged, setMerged] = useState<Partial<Record<Field, string>>>({});
  const [tried, setTried] = useState(false);
  useEffect(() => {
    if (!edit.reviewing) return;
    setChoice({});
    setMerged({});
    setTried(false);
  }, [edit.reviewing]);
  const apply = () => {
    setTried(true);
    if (changed.some((f) => !choice[f])) return;
    if (changed.every((f) => choice[f] === "theirs")) return edit.takeTheirs();
    const pick = (f: Field) => (choice[f] === "theirs" ? theirs[f] : choice[f] === "merge" ? (f === "text" ? (merged[f] ?? mine[f] ?? "") : asText(merged[f] ?? mine[f] ?? "")) : mine[f]);
    // A field picked as mine or merged is sent even if never edited: the user chose it over theirs.
    void edit.keepMine(
      { text: pick("text") ?? "", why: pick("why"), how: pick("how") },
      changed.filter((f) => choice[f] === "mine" || choice[f] === "merge"),
    );
  };
  return (
    <Dialog title={t("facts.card.reviewTitle", { id: displayId })} open={edit.reviewing} onClose={edit.endReview} primary={{ label: t("tasksCard.conflict.apply"), kbd: t("tasksCard.edit.saveKey"), onPress: apply }}>
      {changed.map((f) => (
        <ConflictField
          key={f}
          field={t(fieldNames[f])}
          mine={mine[f] || t("tasksCard.conflict.empty")}
          theirs={theirs[f] || t("tasksCard.conflict.empty")}
          mineBy={you()}
          theirsBy={theirsBy}
          text
          choice={choice[f] ?? null}
          onChoice={(c) => setChoice((x) => ({ ...x, [f]: c }))}
          merged={merged[f] ?? mine[f] ?? ""}
          onMerged={(v) => setMerged((x) => ({ ...x, [f]: v }))}
        />
      ))}
      {tried && changed.some((f) => !choice[f]) && (
        <InlineStatus tone="warning">
          {t("tasksCard.conflict.pick", {
            field: changed
              .filter((f) => !choice[f])
              .map((f) => t(fieldNames[f]))
              .join(", "),
          })}
        </InlineStatus>
      )}
    </Dialog>
  );
}

function Editor({ edit, feedback, displayId }: { edit: FactEdit; feedback: boolean; displayId: string }) {
  const s = useStore(session);
  const signedOut = s === "expired" || s === "signedOut";
  const d = edit.draft ?? { text: "", why: null, how: null };
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      edit.cancel();
    } else if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      e.stopPropagation();
      void edit.save().catch(() => undefined);
    }
  };
  const notice = edit.notice;
  const review = () => (notice?.successor ? openFact(notice.successor, true) : edit.review());
  const lengthLine = edit.tooLong ? t("facts.card.tooLong") : edit.empty ? t("facts.card.empty") : t("facts.card.lines", { n: edit.lines });
  return (
    <>
      <div className="flex flex-col gap-2" onKeyDown={onKeyDown}>
        {notice && <FactConflictNotice notice={notice} onReview={review} onKeepMine={() => void edit.keepMine()} onTakeTheirs={edit.takeTheirs} />}
        <Textarea label={t("facts.card.text")} rows={maxLines} value={d.text} autoFocus invalid={edit.tooLong || edit.empty} hint={lengthLine} onChange={(e) => edit.set({ ...d, text: e.target.value })} />
        {feedback && (
          <>
            <Textarea label={t("facts.card.why")} rows={2} value={d.why ?? ""} onChange={(e) => edit.set({ ...d, why: asText(e.target.value) })} />
            <Textarea label={t("facts.card.how")} rows={2} value={d.how ?? ""} onChange={(e) => edit.set({ ...d, how: asText(e.target.value) })} />
          </>
        )}
        <div className="ah-slot__foot flex items-center gap-2">
          <Button variant="primary" small kbd={t("tasksCard.edit.saveKey")} disabled={edit.busy || edit.tooLong || edit.empty} onClick={() => void edit.save().catch(() => undefined)}>
            {t("tasksCard.edit.save")}
          </Button>
          <Button small kbd={t("key.esc")} onClick={edit.cancel}>
            {t("tasksCard.edit.cancel")}
          </Button>
          {edit.busy && <InlineStatus busy>{t("tasksCard.edit.saving")}</InlineStatus>}
          {!edit.busy && edit.foot && <InlineStatus tone={edit.foot.tone}>{edit.foot.text}</InlineStatus>}
          {!edit.busy && !edit.foot && signedOut && <InlineStatus tone="warning">{t("tasksCard.edit.openWhileSignedOut")}</InlineStatus>}
        </div>
      </div>
      {notice && !notice.successor && <ReviewDialog edit={edit} mine={d} theirs={notice.words} theirsBy={notice.by} displayId={displayId} />}
    </>
  );
}

export function FactText({ fact, words, by, scope, lock, startRef }: { fact: Fact; words: FactWords; by: ProvenanceProps; scope: FactScope; lock: FactLock; startRef: MutableRefObject<(() => void) | null> }) {
  const successor = successorIn(fact);
  const edit = useFactEdit({ factId: fact.id, displayId: fact.displayId, base: words, revision: fact.revision, scope, by, successor });
  // A closed-out fact takes no new editor; one already open stays, with its draft and the notice.
  const readOnly = lock !== null || (fact.validTo != null && !edit.editing);
  const waiting = fieldEdits.isWaiting(useStore(waitingFields), fact.id, "words");
  const feedback = fact.type === "FEEDBACK";
  useEffect(() => {
    startRef.current = edit.start;
  });
  return (
    <WriteFieldSlot title={t("facts.card.text")} readOnly={readOnly} editing={edit.editing} onEdit={edit.start} waiting={waiting} editor={<Editor edit={edit} feedback={feedback} displayId={fact.displayId} />}>
      <Prose text={fact.text} className="max-w-[760px]" />
      {feedback && (
        <dl className="ah-facts__fields">
          <dt>{t("facts.card.why")}</dt>
          <dd>{fact.why ?? t("facts.card.none")}</dd>
          <dt>{t("facts.card.how")}</dt>
          <dd>{fact.howToApply ?? t("facts.card.none")}</dd>
        </dl>
      )}
    </WriteFieldSlot>
  );
}

function Links({ title, rows, empty, note }: { title: string; rows: { key: string; code: string | null; label: string; onOpen: () => void }[]; empty: string; note?: string }) {
  return (
    <FieldSlot title={title} readOnly editing={false} onEdit={() => undefined}>
      {rows.length === 0 ? (
        <div className="ah-links ah-secondary">{empty}</div>
      ) : (
        <div className="ah-links">
          {rows.map((r) => (
            <button key={r.key} type="button" className="ah-links__row" onClick={r.onOpen}>
              {r.code && <span className="ah-mono">{r.code}</span>}
              <span className="ah-links__title">{r.label}</span>
            </button>
          ))}
          {note && <div className="ah-secondary">{note}</div>}
        </div>
      )}
    </FieldSlot>
  );
}

export function FactDetails({ fact }: { fact: Fact }) {
  const day = (v: string | null | undefined) => (v ? formatDate(new Date(v)) : t("facts.card.none"));
  const chain = [...fact.chain.older, ...fact.chain.newer];
  return (
    <>
      <Links title={t("facts.card.appearsIn")} empty={t("facts.card.noCards")} rows={fact.cards.map((c) => ({ key: c.id, code: null, label: c.slug, onOpen: () => openCard(c.id) }))} />
      <Links
        title={t("facts.card.chain")}
        empty={t("facts.card.noChain")}
        note={fact.chain.capped ? t("facts.card.chainCapped") : undefined}
        rows={chain.map((f) => ({ key: f.id, code: f.displayId, label: f.text, onOpen: () => openFact(f.displayId) }))}
      />
      <FieldSlot title={t("facts.card.dates")} readOnly editing={false} onEdit={() => undefined}>
        <dl className="ah-facts__fields">
          <dt>{t("facts.card.validFromField")}</dt>
          <dd className="ah-mono">{day(fact.validFrom)}</dd>
          <dt>{t("facts.card.validToField")}</dt>
          <dd className="ah-mono">{day(fact.validTo)}</dd>
          <dt>{t("facts.card.verifiedField")}</dt>
          <dd className="ah-mono">{fact.verifiedAt ? formatDateTime(new Date(fact.verifiedAt)) : t("facts.card.none")}</dd>
        </dl>
      </FieldSlot>
    </>
  );
}

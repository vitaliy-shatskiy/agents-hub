import { useContext } from "react";
import { graphql, useLazyLoadQuery } from "react-relay";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { Attempt, readOptions } from "../../tasks/card/attempt";
import { AsOfBanner } from "../../tasks/card/AsOfCard";
import { showMoment } from "../../ui/AsOfControl";
import { Chip } from "../../ui/Chip";
import { EmptyState } from "../../ui/EmptyState";
import { FieldSlot, Prose } from "../../ui/FieldSlot";
import { Freshness, type FreshnessState } from "../../ui/Freshness";
import { openFact } from "../tabs";
import type { FactAsOfCardQuery } from "./__generated__/FactAsOfCardQuery.graphql";
import type { FactScope } from "./useFactEdit";

const query = graphql`
  query FactAsOfCardQuery($displayId: String!, $scope: FactScopeInput!, $at: DateTime!) {
    fact(displayId: $displayId, scope: $scope) {
      id
      displayId
      type
      kind
      text
      why
      howToApply
      validFrom
      validTo
      verifiedAt
      freshness
      staleReasons
      retireReason
      chain(cap: 20) {
        older {
          id
          displayId
          text
        }
      }
      asOf(at: $at) {
        seq
        at
        revision
        type
        kind
        text
        why
        howToApply
        validFrom
        validTo
        verifiedAt
        freshness
        staleReasons
        retireReason
      }
    }
  }
`;

function Changed({ now }: { now?: string }) {
  return (
    <Chip tone="info" icon="history" title={now ? t("tasksCard.asOf.changedTip", { value: now }) : undefined}>
      {t("tasksCard.asOf.changed")}
    </Chip>
  );
}

const sameMoment = (a: string | null | undefined, b: string | null | undefined) => (a == null || b == null ? a == null && b == null : new Date(a).getTime() === new Date(b).getTime());

/** A read-only view of a fact at a moment: changed fields carry a "changed since" chip. Before the fact existed it
 * says so and links the predecessor. */
export function FactAsOfCard({ displayId, scope, asOf, active = true }: { displayId: string; scope: FactScope; asOf: string; active?: boolean }) {
  const data = useLazyLoadQuery<FactAsOfCardQuery>(query, { displayId, scope, at: asOf }, readOptions(useContext(Attempt)));
  const now = data.fact;
  const banner = <AsOfBanner code={displayId} asOf={asOf} active={active} />;
  if (!now) return <EmptyState icon="bookmark" title={t("facts.card.missing", { id: displayId })} />;
  const then = now.asOf;
  if (!then) {
    const predecessor = now.chain.older.at(-1) ?? null;
    return (
      <div className="flex flex-col gap-3 p-3" role="region" aria-label={t("facts.asOf.region", { id: displayId, at: showMoment(asOf) })}>
        {banner}
        <p>{t("facts.asOf.notYet", { id: displayId })}</p>
        {predecessor && (
          <p className="flex flex-wrap items-center gap-2">
            <span>{t("facts.asOf.predecessor")}</span>
            <button type="button" className="ah-link ah-mono" onClick={() => openFact(predecessor.displayId, true)}>
              {predecessor.displayId}
            </button>
            <span className="ah-secondary">{predecessor.text}</span>
          </p>
        )}
      </div>
    );
  }
  const type = then.type.toLowerCase();
  const day = (v: string | null | undefined) => (v ? formatDate(new Date(v)) : t("facts.card.none"));
  const feedback = then.type === "FEEDBACK";
  return (
    <div className="flex flex-col gap-3 p-3" role="region" aria-label={t("facts.asOf.region", { id: displayId, at: showMoment(asOf) })}>
      {banner}
      <div className="flex flex-wrap items-center gap-2">
        <span className="ah-mono">{displayId}</span>
        <Chip variant="tag">{then.kind ? `${type} · ${then.kind}` : type}</Chip>
        {(then.type !== now.type || (then.kind ?? null) !== (now.kind ?? null)) && <Changed now={now.kind ? `${now.type.toLowerCase()} · ${now.kind}` : now.type.toLowerCase()} />}
        <Freshness state={then.freshness.toLowerCase() as FreshnessState} title={then.staleReasons.join("\n") || undefined} />
        {then.freshness !== now.freshness && <Changed now={t(`facts.freshness.${now.freshness.toLowerCase() as FreshnessState}`)} />}
      </div>
      <FieldSlot title={t("facts.card.text")} readOnly editing={false} onEdit={() => undefined}>
        {then.text !== now.text && <Changed />}
        <Prose text={then.text} className="max-w-[760px]" />
      </FieldSlot>
      {feedback && (
        <>
          <FieldSlot title={t("facts.card.why")} readOnly editing={false} onEdit={() => undefined}>
            {(then.why ?? null) !== (now.why ?? null) && <Changed />}
            <p>{then.why ?? t("facts.card.none")}</p>
          </FieldSlot>
          <FieldSlot title={t("facts.card.how")} readOnly editing={false} onEdit={() => undefined}>
            {(then.howToApply ?? null) !== (now.howToApply ?? null) && <Changed />}
            <p>{then.howToApply ?? t("facts.card.none")}</p>
          </FieldSlot>
        </>
      )}
      <FieldSlot title={t("facts.card.dates")} readOnly editing={false} onEdit={() => undefined}>
        <dl className="ah-facts__fields">
          <dt>{t("facts.card.validFromField")}</dt>
          <dd className="ah-mono">
            {day(then.validFrom)} {!sameMoment(then.validFrom, now.validFrom) && <Changed now={day(now.validFrom)} />}
          </dd>
          <dt>{t("facts.card.validToField")}</dt>
          <dd className="ah-mono">
            {day(then.validTo)} {!sameMoment(then.validTo, now.validTo) && <Changed now={day(now.validTo)} />}
          </dd>
          <dt>{t("facts.card.verifiedField")}</dt>
          <dd className="ah-mono">
            {then.verifiedAt ? formatDateTime(new Date(then.verifiedAt)) : t("facts.card.none")}{" "}
            {!sameMoment(then.verifiedAt, now.verifiedAt) && <Changed now={now.verifiedAt ? formatDateTime(new Date(now.verifiedAt)) : t("facts.card.none")} />}
          </dd>
        </dl>
      </FieldSlot>
      {then.retireReason && <p>{t("facts.inspector.retired", { reason: then.retireReason })}</p>}
    </div>
  );
}

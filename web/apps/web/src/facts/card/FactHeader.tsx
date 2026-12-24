import { WriteButton } from "../../shell/WriteButton";
import { useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { toast } from "../../shell/toasts";
import { commit, provenanceOf, reasonOf } from "../../tasks/card/writes";
import { Chip } from "../../ui/Chip";
import { Freshness, type FreshnessState } from "../../ui/Freshness";
import { ProjectBadge } from "../../ui/ProjectBadge";
import { InlineStatus } from "../../ui/ui";
import type { FactCard_fact$data } from "./__generated__/FactCard_fact.graphql";
import type { FactHeaderCheckMutation } from "./__generated__/FactHeaderCheckMutation.graphql";
import type { FactHeaderVerifyMutation } from "./__generated__/FactHeaderVerifyMutation.graphql";
import type { FactLock } from "./FactBanners";
import { readFact, type FactScope } from "./useFactEdit";

type Fact = FactCard_fact$data;
export type HeaderLine = { tone: "warning" | "error" | "success"; text: string } | null;
export interface FactActions {
  edit: () => void;
  supersede: () => void;
  retire: () => void;
}

const verifyMutation = graphql`
  mutation FactHeaderVerifyMutation($id: ID!) {
    markFactVerified(id: $id) {
      id
      revision
      verifiedAt
      freshness
      staleReasons
      needsCheck
      checkId
    }
  }
`;

const checkMutation = graphql`
  mutation FactHeaderCheckMutation($id: ID!) {
    runFactCheck(id: $id) {
      holds
      detail
      fact {
        id
        revision
        verifiedAt
        freshness
        staleReasons
        needsCheck
        checkId
      }
    }
  }
`;

/** Allowed on a file-owned fact too: a check does not write it. */
function useChecks(fact: Fact, scope: FactScope, setLine: (l: HeaderLine) => void) {
  const env = useRelayEnvironment();
  // The mutations answer in the fact's own scope, so the card is read again in the view's.
  const reread = () => readFact(env, fact.displayId, scope).catch(() => undefined);
  const [busy, setBusy] = useState(false);
  const run = async (what: () => Promise<void>) => {
    setBusy(true);
    setLine(null);
    try {
      await what();
    } catch (e) {
      setLine({ tone: "error", text: t("facts.card.failedWrite", { reason: reasonOf(e) }) });
    } finally {
      setBusy(false);
    }
  };
  return {
    busy,
    verify: () =>
      run(async () => {
        await commit<FactHeaderVerifyMutation>(env, verifyMutation, { id: fact.id });
        await reread();
        toast({ tone: "success", title: t("facts.card.markVerified"), text: t("facts.card.verified", { id: fact.displayId }) });
      }),
    check: () =>
      run(async () => {
        const r = await commit<FactHeaderCheckMutation>(env, checkMutation, { id: fact.id });
        await reread();
        const { holds, detail } = r.runFactCheck;
        setLine({ tone: holds ? "success" : "warning", text: t(holds ? "facts.card.checkHolds" : "facts.card.checkFails", { detail }) });
      }),
  };
}

export function FactWays({ fact, scope, lock, setLine, actions }: { fact: Fact; scope: FactScope; lock: FactLock; setLine: (l: HeaderLine) => void; actions: FactActions }) {
  const c = useChecks(fact, scope, setLine);
  return (
    <div className="flex flex-wrap items-center gap-2" role="group" aria-label={t("facts.stale.ways")}>
      <WriteButton variant="primary" small icon="checkmark" disabled={c.busy} onClick={() => void c.verify()}>
        {t("facts.card.markVerified")}
      </WriteButton>
      <span title={lock?.why}>
        <WriteButton small icon="pencil" disabled={lock !== null} onClick={actions.edit}>
          {t("facts.card.edit")}
        </WriteButton>
      </span>
      <span title={lock?.why}>
        <WriteButton small variant="ghost" disabled={lock !== null} onClick={actions.retire}>
          {t("facts.card.retire")}
        </WriteButton>
      </span>
      {fact.checkId !== null && (
        <WriteButton small variant="ghost" disabled={c.busy} onClick={() => void c.check()}>
          {t("facts.card.runCheck")}
        </WriteButton>
      )}
    </div>
  );
}

/** On a stale fact the primary Mark verified is in the stale slot, not here. */
export function FactHeader({ fact, scope, lock, line, setLine, actions, primaryVerify }: { fact: Fact; scope: FactScope; lock: FactLock; line: HeaderLine; setLine: (l: HeaderLine) => void; actions: FactActions; primaryVerify: boolean }) {
  const c = useChecks(fact, scope, setLine);
  const id = fact.displayId;
  const copy = () => {
    void navigator.clipboard?.writeText(id);
    toast({ tone: "success", title: t("common.copied"), text: t("facts.card.copied", { id }) });
  };
  const type = fact.type.toLowerCase();
  const last = fact.lastChange.edges[0]?.node;
  // The change log writes only "create" and "update": the verification is the row that changed verifiedAt.
  const verifier = last && (last.changes ?? []).some((c) => c.field === "verifiedAt") ? provenanceOf(last.by).who : null;
  const verified = fact.verifiedAt
    ? verifier
      ? t("facts.card.verifiedBy", { who: verifier, at: formatDateTime(new Date(fact.verifiedAt)) })
      : t("facts.card.verifiedAt", { at: formatDateTime(new Date(fact.verifiedAt)) })
    : t("facts.card.neverVerified");
  const textAction = (label: string, onClick: () => void, kbd?: string) => (
    <span title={lock?.why}>
      <WriteButton small variant="ghost" kbd={kbd} disabled={lock !== null} onClick={onClick}>
        {label}
      </WriteButton>
    </span>
  );
  return (
    <header className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center gap-2">
        <button type="button" className="ah-link ah-mono" title={t("facts.card.copyId", { id })} aria-label={t("facts.card.copyId", { id })} data-card-id onClick={copy}>
          {id}
        </button>
        <Chip variant="tag">{fact.kind ? `${type} · ${fact.kind}` : type}</Chip>
        {fact.project && <ProjectBadge color={fact.project.confirmed ? (fact.project.colourSlot ?? null) : null} name={fact.project.name} work={fact.project.work} unconfirmed={!fact.project.confirmed} />}
        <span className="ah-secondary">{t("facts.card.validFrom", { at: formatDate(new Date(fact.validFrom)) })}</span>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Freshness state={fact.freshness.toLowerCase() as FreshnessState} title={fact.staleReasons.join("\n") || undefined} />
        <span className="ah-secondary">{verified}</span>
        <span className="ml-auto flex flex-wrap items-center gap-1">
          <span data-fact-action="verify" className="contents">
            <WriteButton small variant={primaryVerify ? "primary" : "ghost"} kbd={t("facts.card.markKey")} disabled={c.busy} onClick={() => void c.verify()}>
              {t("facts.card.markVerified")}
            </WriteButton>
          </span>
          {textAction(t("facts.card.edit"), actions.edit, t("facts.card.editKey"))}
          {textAction(t("facts.card.supersede"), actions.supersede)}
          {textAction(t("facts.card.retire"), actions.retire)}
          {fact.checkId !== null && (
            <span data-fact-action="check" className="contents">
              <WriteButton small variant="ghost" kbd={t("facts.card.checkKey")} disabled={c.busy} onClick={() => void c.check()}>
                {t("facts.card.runCheck")}
              </WriteButton>
            </span>
          )}
        </span>
      </div>
      {line && <InlineStatus tone={line.tone}>{line.text}</InlineStatus>}
    </header>
  );
}

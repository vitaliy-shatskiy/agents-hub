import { useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { navigate } from "../../routes";
import { useWriteLock } from "../../shell/readOnly";
import { showMoment } from "../../ui/AsOfControl";
import { Prose } from "../../ui/FieldSlot";
import { Banner } from "../../ui/ui";
import { FactConflictDialog } from "../dialogs/FactConflictDialog";
import { openCard } from "../tabs";
import type { FactCard_fact$data } from "./__generated__/FactCard_fact.graphql";
import type { FactScope } from "./useFactEdit";

type Fact = FactCard_fact$data;

/** file: the directory is still the source; personal: a personal fact shown in a work project (D108). */
export type FactLock = { kind: "file" | "personal" | "retired"; why: string } | null;

/** A personal fact shown in a work project is read-only there: its home is the project of its card. */
export function personalHere(fact: Pick<Fact, "work" | "project">, scope: FactScope, workScope: boolean | null): boolean {
  if (fact.work || !scope.project) return false;
  return workScope ?? (fact.project != null && fact.project.key !== scope.project);
}

export function readOnlyOf(fact: Fact, scope: FactScope, workScope: boolean | null): FactLock {
  if (fact.owner === "FILE") return { kind: "file", why: t("facts.card.fileOwnedTip", { path: fact.fileOwnedPath ?? fact.cards[0]?.realPath ?? "" }) };
  if (personalHere(fact, scope, workScope)) return { kind: "personal", why: t("facts.card.personalTip") };
  return null;
}

const dirOf = (path: string) => path.replace(/[\\/][^\\/]*$/, "");
const factPath = (id: string, q: string) => `/facts/${encodeURIComponent(id)}?${q}`;

export function FactBanners({ fact, scope, workScope }: { fact: Fact; scope: FactScope; workScope: boolean | null }) {
  const [reviewing, setReviewing] = useState(false);
  const lock = useWriteLock();
  const card = fact.cards[0] ?? null;
  const banners = [];
  if (fact.owner === "FILE") {
    const path = fact.fileOwnedPath ?? card?.realPath ?? "";
    const fileCard = fact.cards.find((c) => c.realPath === path) ?? card;
    banners.push(
      <Banner key="file" tone="info" actions={fileCard ? [{ label: t("facts.card.openFile"), onClick: () => openCard(fileCard.id, "file", true) }] : []}>
        <p>{t("facts.card.fileOwned")}</p>
        <Prose inline text={t("facts.card.fileOwnedEdit", { path })} />
      </Banner>,
    );
  }
  if (personalHere(fact, scope, workScope)) {
    const home = fact.project;
    banners.push(
      <Banner key="personal" tone="info" actions={home ? [{ label: t("facts.card.openIn", { name: home.name }), onClick: () => navigate(factPath(fact.displayId, `project=${encodeURIComponent(home.key)}`)) }] : []}>
        {t("facts.card.personal", { card: card?.slug ?? "-" })}
      </Banner>,
    );
  }
  if (fact.work && fact.project == null) {
    banners.push(
      <Banner key="org" tone="info" actions={[{ label: t("facts.card.openOrg", { name: fact.orgName }), onClick: () => navigate(factPath(fact.displayId, `org=${encodeURIComponent(fact.orgName)}`)) }]}>
        <p>{t("facts.card.organisation")}</p>
        {card && <p className="ah-mono">{t("facts.card.organisationPath", { path: dirOf(card.realPath) })}</p>}
      </Banner>,
    );
  }
  const conflict = fact.conflict && fact.conflict.kind !== "content-kept" ? fact.conflict : null;
  if (conflict)
    banners.push(
      <Banner key="conflict" tone="warning" actions={[{ label: t("facts.card.backflowReview"), onClick: () => (lock.locked ? lock.tried() : setReviewing(true)) }]}>
        <p>
          <strong>{t("facts.card.backflow")}</strong>
        </p>
        <p>{t("facts.card.backflowText", { notice: conflict.notice, card: conflict.card.realPath, at: showMoment(conflict.detectedAt) })}</p>
        {conflict.hubText == null && <p>{t("facts.conflict.hiddenDatabase")}</p>}
        {conflict.fileText == null && <p>{t("facts.conflict.hiddenFile")}</p>}
      </Banner>,
    );
  if (banners.length === 0) return null;
  return (
    <div className="flex flex-col gap-2">
      {banners}
      {conflict && <FactConflictDialog open={reviewing} onClose={() => setReviewing(false)} displayId={fact.displayId} scope={scope} conflict={conflict} />}
    </div>
  );
}

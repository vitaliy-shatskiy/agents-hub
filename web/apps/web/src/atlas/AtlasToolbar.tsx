import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { AtlasViewId } from "@agentshub/core/atlas/views";
import { Breadcrumb, type Crumb } from "../ui/atlas/Breadcrumb";
import { Icon } from "../ui/ui";
import { viewTitle } from "./atlasText";

export interface AtlasToolbarProps {
  view: AtlasViewId | null;
  path: readonly string[];
  /** -1 = home, 0 = the view, n = the first n path segments. */
  onCrumb: (depth: number) => void;
  onLink: () => void;
  extra?: ReactNode;
  overlays?: ReactNode;
  asOf?: ReactNode;
}

export function AtlasToolbar(p: AtlasToolbarProps) {
  const crumbs: Crumb[] = [{ id: "-1", label: t("atlasFrame.home"), icon: "services" }];
  const ownCrumbs = p.view === "project" && p.extra != null;
  if (p.view !== null && !ownCrumbs) {
    crumbs.push({ id: "0", label: viewTitle(p.view) });
    p.path.forEach((seg, i) => {
      if (p.view === "project" && i === 1) return;
      crumbs.push({ id: String(i + 1), label: seg, mono: true });
    });
  }
  return (
    <div className="ah-atlas__toolbar" role="toolbar" aria-label={t("atlasFrame.toolbar")}>
      <Breadcrumb label={t("atlasFrame.crumbs")} items={ownCrumbs ? [...crumbs, { id: "0", label: "" }] : crumbs} onSelect={(id) => p.onCrumb(Number(id))} />
      <span className="ah-atlas__spacer" />
      {p.extra}
      {p.overlays}
      {p.asOf}
      <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon ah-btn--sm" aria-label={t("atlasFrame.link")} title={t("atlasFrame.link")} data-atlas-link="" onClick={p.onLink}>
        <Icon name="link" />
      </button>
    </div>
  );
}

import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";

export interface InspectorProps {
  title: string;
  source?: string;
  children: ReactNode;
  footer?: ReactNode;
}

export function NothingSelected({ hint }: { hint: string }) {
  return (
    <Inspector title={t("uiFrame.nothingSelected")}>
      <div className="ah-inspector__section" data-nothing-selected="">
        <h4 className="ah-rule-title">{t("uiFrame.selection")}</h4>
        <span className="ah-secondary">{hint}</span>
      </div>
    </Inspector>
  );
}

export function Inspector(p: InspectorProps) {
  return (
    <aside className="ah-inspector" aria-label={t("uiFrame.details")}>
      <div className="ah-inspector__head">
        <h3 className="ah-inspector__title">{p.title}</h3>
        {p.source && <div className="ah-inspector__sub">{p.source}</div>}
      </div>
      {p.children}
      {p.footer && <div className="ah-inspector__actions">{p.footer}</div>}
    </aside>
  );
}

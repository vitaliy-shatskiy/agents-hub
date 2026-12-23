import type { ReactNode } from "react";
import { Button, Dialog, DialogTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { nodeFamily, nodeIcon, nodeTypeKey, type NodeType } from "@agentshub/core/graph/vocab";
import { Chip } from "../ui/Chip";
import { Legend, type LegendItem } from "../ui/diagram/Legend";
import { SegmentedControl } from "../ui/SegmentedControl";
import { Icon } from "../ui/ui";

export interface GraphToolbarProps {
  maxDepth: number;
  depth: number;
  onDepth: (depth: number) => void;
  canBack: boolean;
  onBack: () => void;
  focusName: string | null;
  focusType?: NodeType | null;
  impact?: boolean;
  freshness: boolean;
  stale: number;
  onFreshness: (on: boolean) => void;
  legend?: readonly LegendItem[];
  extra?: ReactNode;
}

export function LegendButton({ items }: { items: readonly LegendItem[] }) {
  return (
    <DialogTrigger>
      <Button className="ah-btn ah-btn--ghost ah-btn--sm" aria-haspopup="dialog" data-graph-legend="">
        <Icon name="info" />
        <span>{t("graphFrame.legend")}</span>
      </Button>
      <Popover className="ah-overlay" placement="bottom end" offset={4}>
        <Dialog className="ah-popover ah-graph__legendpop" aria-label={t("graphFrame.legend")}>
          <div className="ah-popover__title">
            <Icon name="info" />
            <span>{t("graphFrame.legend")}</span>
          </div>
          <div className="ah-popover__body">
            <Legend items={items} />
          </div>
        </Dialog>
      </Popover>
    </DialogTrigger>
  );
}

export function GraphToolbar(p: GraphToolbarProps) {
  const depths = Array.from({ length: p.maxDepth }, (_, i) => String(i + 1));
  const type = p.focusType ?? null;
  return (
    <div className="ah-graph__toolbar" role="toolbar" aria-label={t("graphFrame.toolbar")}>
      <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon ah-btn--sm" aria-label={t("graphFrame.back")} title={t("graphFrame.back")} disabled={!p.canBack} onClick={p.onBack}>
        <Icon name="arrow-left" />
      </button>
      {p.focusName !== null && (
        <>
          <span className="ah-secondary">{t(p.impact ? "graphFrame.dependsOn" : "graphFrame.around")}</span>
          <span className="ah-graph__focus" data-graph-focus="">
            {type && <span className={`ah-swatch ah-viz-${nodeFamily[type]}`} aria-hidden="true" />}
            {type && <Icon name={nodeIcon[type]} />}
            <span className="ah-graph__focus-name" title={t("graphFrame.focus", { name: p.focusName })}>
              {p.focusName}
            </span>
            {type && <span className="ah-secondary">{t(nodeTypeKey(type) as "graph.type.task")}</span>}
          </span>
          <span className="ah-secondary ah-graph__depth-word">{t("graphFrame.depth")}</span>
          <SegmentedControl label={t("graphFrame.depth")} items={depths.map((d) => ({ id: d, label: d, kbd: d }))} value={String(p.depth)} onChange={(d) => p.onDepth(Number(d))} />
        </>
      )}
      {p.legend && p.legend.length > 0 && <LegendButton items={p.legend} />}
      {p.focusName !== null ? (
        <div className="ah-graph__toolbar-end">
          <Chip icon="time" tone={p.freshness ? "warning" : "neutral"} pressed={p.freshness} title={t("graphFrame.freshnessTip")} onClick={() => p.onFreshness(!p.freshness)}>
            {p.freshness ? t("graphFrame.freshnessOn", { count: p.stale }) : t("graphFrame.freshness")}
          </Chip>
          {p.extra}
        </div>
      ) : (
        p.extra
      )}
    </div>
  );
}

import { useState, type ReactNode } from "react";
import { useSideWidth } from "../ui/SideColumn";

import { t } from "@agentshub/core/i18n/t";
import { kindFaceOf } from "@agentshub/core/graph/vocab";
import type { Reach, Target } from "@agentshub/core/atlas/selection";
import type { AtlasNode, AtlasSet, AtlasViewId } from "@agentshub/core/atlas/views";
import { Badge, Chip } from "../ui/Chip";
import { Freshness } from "../ui/Freshness";
import { Inspector } from "../ui/Inspector";
import { Skeleton } from "../ui/Skeleton";
import { ActivitySplit } from "../ui/SplitPane";
import { ToolWindow } from "../ui/ToolWindow";
import { Banner, Icon, cx } from "../ui/ui";
import { grouped, staleReason, unitsText, viewInfo, viewTitle, when } from "./atlasText";
import { byWord, GenerationRow } from "./GenerationRow";
import type { AtlasCardData, AtlasGenerationRow, AtlasGenerations } from "./types";

/** The resolved selection: a home card, a node, the view's own (a stack, a matrix cell, a scenario step) or
 * nothing. */
export type AtlasSelection = { card: AtlasCardData; generation: AtlasGenerationRow | null } | { view: AtlasViewId; set: AtlasSet | null; ref: string; loading?: boolean; removed?: boolean } | { own: "stack" | "cell" | "step" } | null;

export interface AtlasInspectorProps {
  selection: AtlasSelection;
  generations: AtlasGenerations | null;
  /** "node:<ref>", "card:<view>", "stack:<id>", "cell:<row>|<col>", "step:<n>" or "". */
  selected?: string;
  reach: (ref: string) => Reach;
  onSelect: (to: Target) => void;
  onCopyLink: () => void;
  fresh?: number;
  onRefresh?: () => void;
  extra?: ReactNode;
  /** At 1280 px and below the column is an overlay, open only while it has something to show. */
  overlay?: boolean;
}

export function connections(set: AtlasSet, ref: string) {
  const byRef = new Map(set.nodes.map((n) => [n.ref, n]));
  const groups = new Map<string, { edge: AtlasSet["edges"][number]; other: AtlasNode | undefined; outgoing: boolean }[]>();
  for (const e of set.edges) {
    if (e.from !== ref && e.to !== ref) continue;
    const outgoing = e.from === ref;
    const list = groups.get(e.kind) ?? [];
    list.push({ edge: e, other: byRef.get(outgoing ? e.to : e.from), outgoing });
    groups.set(e.kind, list);
  }
  return [...groups.entries()].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0));
}

function CardDetails({ card, generation }: { card: AtlasCardData; generation: AtlasGenerationRow | null }) {
  const info = viewInfo(card.view);
  const reason = staleReason(card.stale);
  const at = when(card.generatedAt);
  // Push or refresh is known only for a card made by the scope's newest generation.
  const own = generation && card.generatedAt !== null && Date.parse(generation.at) === Date.parse(card.generatedAt) ? generation : null;
  return (
    <Inspector title={t(info.titleKey)}>
      <div className="ah-inspector__section">
        <h4 className="ah-rule-title">{t("atlasFrame.question")}</h4>
        <p>{t(info.questionKey)}</p>
      </div>
      <div className="ah-inspector__section">
        <h4 className="ah-rule-title">{t("atlasFrame.size")}</h4>
        <p className="ah-mono" data-units="">
          {unitsText(card.units, card.capped)}
        </p>
      </div>
      <div className="ah-inspector__section" data-generated="">
        <h4 className="ah-rule-title">{t("atlasFrame.generated")}</h4>
        <p>{at ? (own ? t("atlasFrame.generatedBy", { at, by: byWord(own.by) }) : at) : t("atlasFrame.notGenerated")}</p>
        {reason && (
          <Freshness state="check" title={reason}>
            {reason}
          </Freshness>
        )}
      </div>
    </Inspector>
  );
}

function NodeDetails({
  view,
  set,
  ref,
  loading,
  removed,
  reach,
  onSelect,
  onCopyLink,
}: {
  view: AtlasViewId;
  set: AtlasSet | null;
  ref: string;
  loading: boolean;
  removed: boolean;
  reach: (ref: string) => Reach;
  onSelect: (to: Target) => void;
  onCopyLink: () => void;
}) {
  const node = set?.nodes.find((n) => n.ref === ref) ?? null;
  if (!node && loading)
    return (
      <Inspector title={viewTitle(view)}>
        <Skeleton variant="block" height="120px" label={t("atlasFrame.loading")} />
      </Inspector>
    );
  if (!set || !node)
    return (
      <Inspector title={t("atlasFrame.nothingSelectedTitle")}>
        <div className="ah-inspector__section">
          <h4 className="ah-rule-title">{t("atlasFrame.selection")}</h4>
          <span className="ah-secondary">{t("atlasFrame.nothingSelected")}</span>
        </div>
      </Inspector>
    );
  const face = kindFaceOf(node.kind, node.unresolved);
  const groups = connections(set, ref);
  return (
    <Inspector
      title={node.label || node.key}
      footer={
        <button type="button" className="ah-btn ah-btn--sm" onClick={onCopyLink}>
          <Icon name="link" />
          {t("atlasFrame.copyLink")}
        </button>
      }
    >
      <div className="ah-inspector__section">
        <h4 className="ah-rule-title">{t("atlasFrame.kind")}</h4>
        <Chip icon={face.icon}>{node.kind}</Chip>
        {removed && (
          <Chip tone="error" icon="remove" data={{ "data-removed": "" }}>
            {t("atlasAsof.legend.removed")}
          </Chip>
        )}
      </div>
      <div className="ah-inspector__section">
        <h4 className="ah-rule-title">{t("atlasFrame.fullName")}</h4>
        <code className="ah-mono" data-full-name="">
          {node.key}
        </code>
      </div>
      <div className="ah-inspector__section" data-source="">
        <h4 className="ah-rule-title">{t("atlasFrame.source")}</h4>
        {node.source ? (
          <code className="ah-mono">{node.source.line !== null ? t("atlasFrame.sourceLine", { path: node.source.path, line: node.source.line }) : node.source.path}</code>
        ) : (
          <p className="ah-secondary">{t("atlasFrame.noSource")}</p>
        )}
      </div>
      {node.sourceChanged && (
        <div className="ah-inspector__section" data-check="">
          <h4 className="ah-rule-title">
            <Icon name="time" />
            {t("atlasFrame.check")}
          </h4>
          <p>{t("atlasFrame.checkText", { path: node.sourceChanged.path, at: when(node.sourceChanged.at) ?? "" })}</p>
        </div>
      )}
      <div className="ah-inspector__section">
        <h4 className="ah-rule-title">{t("atlasFrame.connections")}</h4>
        {groups.length === 0 ? (
          <p className="ah-secondary">{t("atlasFrame.noConnections")}</p>
        ) : (
          <div className="ah-links" data-connections="">
            {groups.map(([kind, rows]) => (
              <section key={kind} className="ah-links__group" aria-label={t("atlasFrame.connectionGroup", { kind, count: rows.length })}>
                <h4 className="ah-rule-title">
                  <span className="ah-mono">{kind}</span>
                  <span className="ah-badge">{grouped(rows.length)}</span>
                </h4>
                {rows.map((r) => {
                  const other = r.other;
                  const otherRef = r.outgoing ? r.edge.to : r.edge.from;
                  const name = other ? other.label || other.key : otherRef;
                  // A row for an undrawn node stays focusable and says why; a click on it writes nothing.
                  const to = reach(otherRef);
                  const reason = to.why === "hidden" ? t("atlasFrame.row.hidden") : to.why === "level" ? t("atlasFrame.row.level") : null;
                  return (
                    <button
                      key={r.edge.id}
                      type="button"
                      className="ah-links__row"
                      title={otherRef}
                      aria-disabled={to.target === null || undefined}
                      aria-label={reason === null ? t("atlasFrame.selectRow", { name }) : t("atlasFrame.rowOff", { name, reason })}
                      onClick={() => {
                        if (to.target !== null) onSelect(to.target);
                      }}
                    >
                      <Icon name={r.outgoing ? "arrow-right" : "arrow-left"} size={12} label={r.outgoing ? t("atlasFrame.outgoing") : t("atlasFrame.incoming")} />
                      <span className={cx("ah-links__title", to.target === null && "ah-secondary")}>{name}</span>
                      {reason !== null ? (
                        <span className="ah-links__end ah-secondary" data-row-off={to.why ?? ""}>
                          {reason}
                        </span>
                      ) : (
                        r.edge.sourcePath && <span className="ah-links__end ah-mono">{r.edge.sourcePath.split("/").pop()}</span>
                      )}
                    </button>
                  );
                })}
              </section>
            ))}
          </div>
        )}
      </div>
    </Inspector>
  );
}

export function AtlasInspector(p: AtlasInspectorProps) {
  const s = p.selection;

  const [paneWidth, paneHandle] = useSideWidth("atlas", "right", !!p.overlay);
  const [inspectorClosed, setInspectorClosed] = useState(false);
  const [activityClosed, setActivityClosed] = useState(false);
  const reading = s !== null && "ref" in s && !!s.loading;
  if (p.overlay && (reading || (s === null && !p.extra))) return null;
  const part = p.extra ? (
    <div className="ah-atlas__part" data-view-inspector="">
      {p.extra}
    </div>
  ) : null;
  const none = (
    <Inspector title={t("atlasFrame.nothingSelectedTitle")}>
      <div className="ah-inspector__section" data-nothing-selected="">
        <h4 className="ah-rule-title">{t("atlasFrame.selection")}</h4>
        <span className="ah-secondary">{t("atlasFrame.nothingSelected")}</span>
      </div>
    </Inspector>
  );
  const closed = !p.overlay && inspectorClosed && activityClosed;
  const stripe = p.overlay ? null : (
    <nav className="ah-stripe" aria-label={t("atlasFrame.rightStripe")} data-atlas-stripe="">
      {(
        [
          ["inspector", "info", t("atlasFrame.inspector"), inspectorClosed, setInspectorClosed],
          ["activity", "activity", t("atlasFrame.activity"), activityClosed, setActivityClosed],
        ] as const
      ).map(([id, icon, label, off, set]) => (
        <button key={id} type="button" className="ah-stripe__btn" data-stripe={id} aria-label={label} title={label} aria-pressed={!off} onClick={() => set(!off)}>
          <Icon name={icon} size={20} />
        </button>
      ))}
    </nav>
  );
  const inspector = (
    <ToolWindow title={t("atlasFrame.inspector")} collapsible collapsed={inspectorClosed} onCollapse={setInspectorClosed}>
      {s === null || "own" in s ? (
        (part ?? none)
      ) : "card" in s ? (
        <CardDetails card={s.card} generation={s.generation} />
      ) : (
        <>
          <NodeDetails view={s.view} set={s.set} ref={s.ref} loading={!!s.loading} removed={!!s.removed} reach={p.reach} onSelect={p.onSelect} onCopyLink={p.onCopyLink} />
          {part}
        </>
      )}
    </ToolWindow>
  );
  const activity = (
    <ToolWindow
      title={t("atlasFrame.activity")}
      ruled
      collapsible
      collapsed={activityClosed}
      onCollapse={setActivityClosed}
      actions={
        (p.fresh ?? 0) > 0 && (
          <button type="button" className="ah-act__new" title={t("atlasFrame.activityNewTitle")} onClick={p.onRefresh}>
            <Badge variant="new">{t("atlasFrame.activityNew", { n: p.fresh ?? 0 })}</Badge>
          </button>
        )
      }
      footer={
        <div className="ah-secondary" data-activity-footer="">
          {t("atlasFrame.activityFooter")}
        </div>
      }
    >
      {p.generations?.error && <Banner tone="error">{t("atlasFrame.activityFailed", { reason: p.generations.error })}</Banner>}
      {(p.generations?.rows.length ?? 0) > 0 ? (
        <ol className="ah-act-list" data-activity="">
          {p.generations!.rows.map((g) => (
            <GenerationRow key={g.id} g={g} />
          ))}
        </ol>
      ) : p.generations?.loading ? (
        <Skeleton variant="block" height="120px" label={t("atlasFrame.loading")} />
      ) : p.generations?.error ? null : (
        <p className="ah-atlas__part ah-secondary">{t("atlasFrame.activityEmpty")}</p>
      )}
      {p.generations?.hasMore && (
        <button type="button" className="ah-btn ah-btn--ghost ah-btn--sm" disabled={p.generations.loading} onClick={p.generations.more}>
          {t("atlasFrame.activityMore")}
        </button>
      )}
    </ToolWindow>
  );
  return (
    <div className={cx("ah-atlas__right", closed && "ah-atlas__right--closed", p.overlay && "ah-overlay fixed top-12 right-2 bottom-8")} data-selected={p.selected ?? ""} style={p.overlay ? { zIndex: "var(--layer-sheet)" } : undefined}>
      {!closed && (
        <div className="ah-atlas__panes" data-side="right" style={p.overlay ? undefined : { width: paneWidth, position: "relative" }}>
          {paneHandle}
          <ActivitySplit screen="atlas" first={inspector} second={activity} />
        </div>
      )}
      {stripe}
    </div>
  );
}

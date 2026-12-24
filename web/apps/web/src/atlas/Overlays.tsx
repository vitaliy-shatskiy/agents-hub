import { useMemo, type ReactNode } from "react";
import type { AtlasCanvas } from "@agentshub/core/atlas/canvas";
import type { AtlasDiff } from "@agentshub/core/atlas/diff";
import { containerTasks, generationSteps, nodeCommits, overlayOn, overlaysOffered, type NodeCommits, type OverlayId, type TaskOverlay } from "@agentshub/core/atlas/overlays";
import { put, type ViewBase } from "@agentshub/core/atlas/selection";
import type { ViewUrl } from "@agentshub/core/atlas/url";
import type { AtlasNode, AtlasViewId } from "@agentshub/core/atlas/views";
import type { IconName } from "@agentshub/core/icons";
import type { atlasAsof } from "@agentshub/core/i18n/en.atlas-asof";
import { t } from "@agentshub/core/i18n/t";
import type { GraphLayout, Id } from "@agentshub/core/layout/types";
import { statusOrder, type DisplayStatus } from "@agentshub/core/tasks/vocab";
import { AsOfBar } from "../graph/AsOfBar";
import { toast } from "../shell/toasts";
import { showMoment } from "../ui/AsOfControl";
import { Chip } from "../ui/Chip";
import type { NodeFace } from "../ui/diagram/Diagram";
import type { LegendItem } from "../ui/diagram/Legend";
import { SegmentedControl } from "../ui/SegmentedControl";
import { statusIcon } from "../ui/TaskStatus";
import { Banner, Icon } from "../ui/ui";
import type { AtlasCanvasProps } from "./types";
import { useOnUrl } from "./views/viewHooks";

type AsofKey = keyof typeof atlasAsof;
type AsofPlural = { [K in AsofKey]: K extends `${infer B}.one` ? B : never }[AsofKey];
const pl = (base: AsofPlural, count: number, vars: Record<string, string | number> = {}) => t(`${base}.${count === 1 ? "one" : "other"}` as AsofKey, { count, ...vars });

/** `ViewBase` keeps the selection keys out of a write, by type. */
type Writes = { url: ViewBase; onUrl: AtlasCanvasProps["onUrl"] };

export const noMarkViews: ReadonlySet<AtlasViewId> = new Set<AtlasViewId>(["matrix", "dynamic"]);

const displayStatus = (s: string): DisplayStatus | null => statusOrder.find((x) => x === s.toLowerCase()) ?? null;
const statusWord = (s: string): string => {
  const d = displayStatus(s);
  return d === null ? s : t(`uiList.status.${d}`);
};
const iconOf = (s: string): IconName => statusIcon[displayStatus(s) ?? statusOrder[0]!];
const statusColor = (s: string): string | undefined => {
  const d = displayStatus(s);
  return d === null ? undefined : `var(--task-${d === "in_progress" ? "progress" : d})`;
};
export const readClock = (at: string): string => showMoment(at, true);

export function OverlayChips(p: Writes & { tasks: TaskOverlay | null; tasksLoading?: boolean; tasksError?: string | null }): ReactNode {
  const { url, tasks } = p;
  const write = useOnUrl(p);
  const offered = overlaysOffered(url);
  if (offered.length === 0) return null;
  const on = overlayOn(url);
  const toggle = (id: OverlayId) => () => write(put(url, { overlay: url.overlay === id ? null : id }));
  return (
    <span className="ah-atlas__chips" role="group" aria-label={t("atlasAsof.overlays")}>
      {offered.map((id) => {
        if (id === "commits")
          return (
            <Chip key={id} icon="commit" tone={on === id ? "info" : "neutral"} pressed={on === id} title={t("atlasAsof.chip.commitsTip")} data={{ "data-overlay": id }} onClick={toggle(id)}>
              {t("atlasAsof.chip.commits")}
            </Chip>
          );
        if (url.asOf !== null)
          return (
            <Chip
              key={id}
              icon="task"
              disabled={t("atlasAsof.chip.tasksLiveOnlyTip")}
              data={{ "data-overlay": id }}
              onClick={() => toast({ tone: "info", title: t("atlasAsof.chip.tasksLiveOnly"), text: t("atlasAsof.chip.tasksLiveOnlyTip") })}
            >
              {t("atlasAsof.chip.tasksLiveOnly")}
            </Chip>
          );
        const read = on === id && tasks !== null ? readClock(tasks.readAt) : null;
        const failed = on === id && tasks === null ? (p.tasksError ?? null) : null;
        const reading = on === id && tasks === null && failed === null && !!p.tasksLoading;
        return (
          <Chip
            key={id}
            icon="task"
            tone={failed !== null ? "error" : on === id ? "info" : "neutral"}
            pressed={on === id}
            title={failed !== null ? t("atlasAsof.chip.tasksFailedTip", { reason: failed }) : read === null ? t("atlasAsof.chip.tasksTip") : t("atlasAsof.chip.tasksReadTip", { at: read })}
            data={{ "data-overlay": id }}
            onClick={toggle(id)}
          >
            {failed !== null ? t("atlasAsof.chip.tasksFailed") : reading ? t("atlasAsof.chip.tasksReading") : read === null || tasks === null ? t("atlasAsof.chip.tasks") : pl("atlasAsof.chip.tasksRead", tasks.total, { at: read })}
          </Chip>
        );
      })}
    </span>
  );
}

export function AtlasAsOf(p: Writes & { generations: readonly { at: string }[] | null }): ReactNode {
  const { url, generations } = p;
  const write = useOnUrl(p);
  const steps = useMemo(
    () =>
      generations === null
        ? null
        : generationSteps(
            generations.map((g) => g.at),
            url.asOf,
          ),
    [generations, url.asOf],
  );
  return (
    <AsOfBar
      at={url.asOf}
      before={steps?.before ?? null}
      after={steps?.after ?? null}
      words={{ menu: t("atlasAsof.menu"), dialog: t("atlasAsof.dialog") }}
      onPick={(at) => write(put(url, { asOf: at, diff: at === null ? false : url.diff }))}
    />
  );
}

/** The numbers are what `diffSets` found, not what is drawn. */
export function diffWords(diff: AtlasDiff): string[] {
  const parts: [AsofPlural, number][] = [
    ["atlasAsof.banner.nodesAdded", diff.nodes.added],
    ["atlasAsof.banner.nodesRemoved", diff.nodes.removed],
    ["atlasAsof.banner.nodesChanged", diff.nodes.changed],
    ["atlasAsof.banner.edgesAdded", diff.edges.added],
    ["atlasAsof.banner.edgesRemoved", diff.edges.removed],
    ["atlasAsof.banner.edgesChanged", diff.edges.changed],
  ];
  return parts.filter(([, n]) => n > 0).map(([base, n]) => pl(base, n));
}

export function AtlasAsOfBanner(p: Writes & { diff: AtlasDiff | null }): ReactNode {
  const { url, diff } = p;
  const write = useOnUrl(p);
  if (url.view === null || url.asOf === null) return null;
  const words = diff === null ? [] : diffWords(diff);
  const since = diff === null ? t("atlasAsof.banner.reading") : words.length === 0 ? t("atlasAsof.banner.nothing") : t("atlasAsof.banner.since", { list: words.join(t("atlasAsof.join")) });
  const why = noMarkViews.has(url.view) ? t("atlasAsof.show.noMarks") : diff === null ? t("atlasAsof.show.reading") : words.length === 0 ? t("atlasAsof.show.nothing") : null;
  return (
    <div className="ah-atlas__asof" data-atlas-asof="">
      <Banner tone="info" actions={[{ label: t("atlasAsof.banner.back"), onClick: () => write(put(url, { asOf: null, diff: false })) }]}>
        {[t("atlasAsof.banner.title", { at: showMoment(url.asOf) }), t("atlasAsof.banner.readOnly"), since].join(" ")}
      </Banner>
      <div className="ah-atlas__show">
        <span className="ah-secondary">{t("atlasAsof.show")}</span>
        <SegmentedControl
          label={t("atlasAsof.show.label")}
          items={[
            { id: "then", label: t("atlasAsof.show.then") },
            { id: "diff", label: t("atlasAsof.show.diff"), disabled: why, title: t("atlasAsof.show.diffTip") },
          ]}
          value={url.diff ? "diff" : "then"}
          onChange={(id) => write(put(url, { diff: id === "diff" }))}
        />
      </div>
    </div>
  );
}

export function commitWords(c: NodeCommits): { end: string; words: string } {
  const ago = c.daysAgo === null ? null : c.daysAgo <= 0 ? t("atlasAsof.commits.today") : pl("atlasAsof.commits.ago", c.daysAgo);
  if (c.commits === 0 || ago === null) return { end: String(c.commits), words: t("atlasAsof.commits.none") };
  return { end: t("atlasAsof.commits.end", { count: c.commits, ago }), words: pl("atlasAsof.commits.tip", c.commits, { ago }) };
}

export function taskWords(o: TaskOverlay, container: string): string {
  const ct = containerTasks(o, container);
  if (ct.total === 0) return t("atlasAsof.tasks.none");
  return pl("atlasAsof.tasks.words", ct.total, { list: ct.counts.map((c) => t("atlasAsof.tasks.status", { count: c.count, status: statusWord(c.status) })).join(t("atlasAsof.join")) });
}

export function overlayFaces(faces: Map<Id, NodeFace>, canvas: AtlasCanvas, layout: GraphLayout, url: ViewUrl, tasks: TaskOverlay | null, at: string): Map<Id, NodeFace> {
  const on = overlayOn(url);
  if (on === null || (on === "tasks" && tasks === null)) return faces;
  const join = t("atlasMaps.tipJoin");
  for (const n of layout.nodes) {
    const node = canvas.byRef.get(n.id);
    const face = faces.get(n.id);
    if (!node || !face) continue;
    if (on === "commits") {
      const c = nodeCommits(node, at);
      if (c === null) continue;
      const said = commitWords(c);
      faces.set(n.id, {
        ...face,
        heat: c.heat,
        tooltip: [face.tooltip, said.words].join(join),
        marks: [...(face.marks ?? []), said.words],
        end: (
          <>
            {face.end}
            <span className="ah-atlas__commits">{said.end}</span>
          </>
        ),
      });
    } else if (tasks !== null && node.kind === "container") {
      const ct = containerTasks(tasks, node.key);
      const words = taskWords(tasks, node.key);
      const marksNode = (
        <span className="ah-atlas__tasks">
          {ct.total === 0
            ? words
            : ct.counts.map((c) => (
                <span key={c.status} className="ah-atlas__task" data-task-status={c.status.toLowerCase()} style={{ color: statusColor(c.status) }}>
                  <Icon name={iconOf(c.status)} size={12} />
                  <span className="ah-mono ah-secondary">{c.count}</span>
                </span>
              ))}
        </span>
      );
      const twoLines = n.box.h >= 52;
      faces.set(n.id, {
        ...face,
        tooltip: [face.tooltip, words].join(join),
        marks: [...(face.marks ?? []), words],
        data: { "data-node-tasks": String(ct.total) },
        ...(twoLines
          ? { subtitle: words, sub: marksNode }
          : {
              end: (
                <>
                  {face.end}
                  {marksNode}
                </>
              ),
            }),
      });
    }
  }
  return faces;
}

export function overlayLegend(url: ViewUrl, tasks: TaskOverlay | null): LegendItem[] {
  const on = overlayOn(url);
  if (on === "commits") return [{ kind: "heat", label: t("atlasAsof.legend.heat") }];
  if (on !== "tasks" || tasks === null) return [];
  return (["open", "in_progress", "blocked", "waiting"] as const).map((s, i) => ({
    kind: "icon" as const,
    icon: statusIcon[s],
    color: statusColor(s),
    label: i === 0 ? t("atlasAsof.legend.tasks", { status: statusWord(s) }) : statusWord(s),
  }));
}

export function overlayInspector(node: AtlasNode | null, url: ViewUrl, tasks: TaskOverlay | null, at: string): ReactNode | null {
  const on = overlayOn(url);
  if (node === null || on === null) return null;
  const c = on === "commits" ? nodeCommits(node, at) : null;
  const words = c !== null ? commitWords(c).words : on === "tasks" && tasks !== null && node.kind === "container" ? taskWords(tasks, node.key) : null;
  if (words === null) return null;
  return (
    <div data-overlay-inspector={on}>
      <h4 className="ah-rule-title">{t(on === "commits" ? "atlasAsof.chip.commits" : "atlasAsof.chip.tasks")}</h4>
      <p className="ah-secondary">{words}</p>
    </div>
  );
}

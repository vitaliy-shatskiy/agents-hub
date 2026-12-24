import { useMemo } from "react";
import { componentAttrs, scenarioAttrs, tableAttrs } from "@agentshub/core/atlas/attrs";
import { componentModule, deriveProject, type C4Level } from "@agentshub/core/atlas/project";
import { orderedSteps } from "@agentshub/core/atlas/scenario";
import { changedView, opened, type ViewWrite } from "@agentshub/core/atlas/selection";
import { defaultAtlasUrl, noSelection, projectPath, type ViewUrl } from "@agentshub/core/atlas/url";
import type { AtlasNode, AtlasSet } from "@agentshub/core/atlas/views";
import { canWriteView } from "@agentshub/core/atlas/write";
import { t } from "@agentshub/core/i18n/t";
import type { BandLayoutInput } from "@agentshub/core/layout/bands";
import { byCodeUnit } from "@agentshub/core/layout/geometry";
import type { ZoomLevel } from "@agentshub/core/layout/types";
import { Breadcrumb } from "../../ui/atlas/Breadcrumb";
import { showMoment } from "../../ui/AsOfControl";
import { EmptyState } from "../../ui/EmptyState";
import { Kbd } from "../../ui/Kbd";
import { pressedKey } from "../../ui/shortcut";
import { SegmentedControl } from "../../ui/SegmentedControl";
import { overlayFaces, overlayInspector, overlayLegend } from "../Overlays";
import type { AtlasFooterPart } from "@agentshub/core/atlas/footer";
import type { AtlasCanvasProps } from "../types";
import { lineLegend, noteEnd, noteWords } from "./nodeNotes";
import { CanvasStage, CapLine, facesOf, legendOf, useFooter, useLaidOut, useToolbar, type StageKey } from "./canvasStage";
import { isStack, saidFaces, selected as selectedUrl, stackOpened, useStackPanel, zoomStep } from "./mapView";
import { sourceOf } from "@agentshub/core/atlas/canvas";
import { bandLevels, fitLevel, useCanvasContext, useDrawn, useOnUrl, useSlot } from "./viewHooks";

export const c4Levels: readonly C4Level[] = ["context", "container", "component", "code"];

/** Null with no project in the path. Segments the URL already has are kept. */
export function levelPath(path: readonly string[], level: C4Level, container: string | null = null): string[] | null {
  return projectPath(path[0], level, path[2] ?? container, path[3], path[4]);
}

export function upPath(path: readonly string[]): string[] | null {
  const [key, level = "context", container, module] = path;
  if (level === "code") return projectPath(key, "component", container, module);
  if (level === "component" && module !== undefined) return projectPath(key, "component", container);
  if (level === "component") return projectPath(key, "container");
  if (level === "container") return projectPath(key, "context");
  return null;
}

/** Null when there is nowhere to go or the place cannot be written (the node then says why). */
export function drill(url: ViewUrl, set: AtlasSet, level: C4Level, n: AtlasNode): ViewWrite | null {
  const [key, , container, module] = url.path;
  const to = (path: string[] | null): ViewWrite | null => (path === null ? null : changedView(url, "path", { path }));
  if (n.kind === "table") return opened({ ...defaultAtlasUrl("data-model"), path: tableModule(n) === "" ? [] : [tableModule(n)], node: n.ref, project: url.project, org: url.org });
  if (n.kind === "rpc") return scenarioOf(url, set, n);
  if (level === "context") return to(projectPath(key, "container"));
  if (level === "container" && n.kind === "container") return to(projectPath(key, "component", n.key));
  if (level === "component" && n.kind === "module") {
    const name = n.ref.slice("module:".length);
    return to(projectPath(key, "component", container ?? containerOfModule(set, key ?? "", name), name));
  }
  if (level === "component" && n.kind === "component") {
    const name = module ?? (componentModule(n) === "" ? null : componentModule(n));
    return to(projectPath(key, "code", container ?? (name === null ? null : containerOfModule(set, key ?? "", name)), name, n.key));
  }
  return null;
}

export function moduleContainers(set: AtlasSet, key: string, module: string): { key: string; count: number }[] {
  const mine = set.nodes.filter((x) => x.projectKeys.includes(key));
  const containers = mine.filter((x) => x.kind === "container");
  const count = new Map<string, number>();
  for (const c of mine) {
    if (c.kind !== "component" || componentModule(c) !== module) continue;
    const r = componentAttrs(c.attrs);
    const project = r.ok ? r.value.project : null;
    const found = containers.find((x) => x.key === project || x.label === project);
    if (found) count.set(found.key, (count.get(found.key) ?? 0) + 1);
  }
  return [...count].map(([k, n]) => ({ key: k, count: n })).sort((a, b) => b.count - a.count || byCodeUnit(a.key, b.key));
}

export const containerOfModule = (set: AtlasSet, key: string, module: string): string | null => moduleContainers(set, key, module)[0]?.key ?? null;

export function moduleWords(set: AtlasSet, path: readonly string[], n: AtlasNode): string[] {
  const [key, level, container] = path;
  if (n.kind !== "module" || level !== "component" || container !== undefined || key === undefined) return [];
  const [, ...others] = moduleContainers(set, key, n.ref.slice("module:".length));
  if (others.length === 0) return containerOfModule(set, key, n.ref.slice("module:".length)) === null ? [t("atlasProject.module.noContainer")] : [];
  return [t("atlasProject.module.elsewhere", { count: others.reduce((s, x) => s + x.count, 0) })];
}

const tableModule = (n: AtlasNode) => {
  const r = tableAttrs(n.attrs);
  return r.ok ? (r.value.module ?? "") : "";
};

export function scenarioOf(url: ViewUrl, set: AtlasSet, rpc: AtlasNode): ViewWrite | null {
  for (const s of set.nodes.filter((x) => x.kind === "scenario")) {
    const r = scenarioAttrs(s.attrs);
    if (!r.ok) continue;
    const step = orderedSteps(r.value).find((x) => x.to === rpc.ref || x.to === rpc.key || x.from === rpc.ref || x.from === rpc.key);
    if (step) return opened({ ...defaultAtlasUrl("dynamic"), ...noSelection, path: [s.key], step: step.n, project: url.project, org: url.org });
  }
  return null;
}

export function ProjectView(p: AtlasCanvasProps) {
  const ctx = useCanvasContext(p);
  const derived = useMemo(() => deriveProject(p.set, p.url, ctx), [p.set, p.url, ctx]);
  const { canvas, level, crumbs } = derived;
  const laid = useLaidOut(canvas, p.selection, p.measure);
  useDrawn(p, laid.drawn);
  const noContainers = useMemo(() => {
    const k = p.url.path[0];
    return k !== undefined && p.set.nodes.some((n) => n.projectKeys.includes(k)) && !p.set.nodes.some((n) => n.kind === "container" && n.projectKeys.includes(k));
  }, [p.set, p.url]);
  const ownFooter = useMemo((): readonly AtlasFooterPart[] | null => {
    if (!noContainers) return null;
    const name = crumbs[0]?.label ?? p.url.path[0] ?? "";
    return [p.set.generation ? { key: "atlas.footer.noContainers", args: { name, at: showMoment(p.set.generation.at) } } : { key: "atlas.footer.noContainersNoGen", args: { name } }];
  }, [noContainers, crumbs, p.set, p.url]);
  useFooter("project", p.set, canvas, laid.layout, level, p.onFooter, ownFooter);
  const { url, set } = p;
  const tasks = p.tasks ?? null;
  const clock = useMemo(() => new Date().toISOString(), []);
  const at = p.at ?? url.asOf ?? clock;
  const faces = useMemo(
    () =>
      overlayFaces(
        saidFaces(
          canvas,
          laid,
          facesOf(canvas, laid, (id) => noteEnd(canvas.notes.get(id))),
          (id, n) => [...noteWords(canvas.notes.get(id)), ...moduleWords(set, url.path, n)],
        ),
        canvas,
        laid.layout,
        url,
        tasks,
        at,
      ),
    [canvas, laid, set, url, tasks, at],
  );

  const legend = useMemo(
    () => [
      ...(level === "code"
        ? legendOf(canvas, lineLegend)
        : [
            { kind: "box" as const, label: t("atlasMaps.legend.built") },
            { kind: "box" as const, state: "planned" as const, label: t("atlasMaps.legend.planned") },
          ]),
      ...(level === "component"
        ? [
            { kind: "icon" as const, icon: "time" as const, color: "var(--warning)", label: t("atlasMaps.legend.changed") },
            { kind: "line" as const, label: t("atlasProject.legend.edgeNamed") },
          ]
        : []),
      ...overlayLegend(url, tasks),
    ],
    [canvas, url, tasks, level],
  );
  const onUrl = useOnUrl(p);
  const key = url.path[0] ?? null;
  const known = key !== null && set.nodes.some((n) => n.projectKeys.includes(key));
  const selected = laid.selectedId === null ? null : (canvas.byRef.get(laid.selectedId) ?? null);
  const hasContainers = !noContainers;
  // Context draws the project's repositories and own systems (both moments in diff mode); external systems alone draw
  // nothing.
  const hasContext = key !== null && sourceOf(set, ctx).nodes.some((n) => n.projectKeys.includes(key) && (n.kind === "repo" || (n.kind === "system" && n.attrs.c4 !== "external")));
  const projectName = crumbs[0]?.label ?? key ?? "";

  const levelUrl = (l: C4Level): ViewWrite | null => {
    const path = levelPath(url.path, l, (l === "component" || l === "code") && selected?.kind === "container" ? selected.key : null);
    return path === null ? null : changedView(url, "path", { path });
  };
  const toLevel = (l: C4Level) => {
    const next = l === level ? null : levelUrl(l);
    if (canWriteView(next)) onUrl(next, true);
    return canWriteView(next);
  };
  const toolbar = useMemo(
    () => (
      <>
        <Breadcrumb
          label={t("atlasProject.project.label")}
          items={crumbs}
          onSelect={(id) => {
            const crumb = crumbs.find((c) => c.id === id);
            if (crumb) onUrl(changedView(url, "path", { path: crumb.path }), true);
          }}
        />
        <SegmentedControl
          label={t("atlasProject.project.levels")}
          items={c4Levels.map((l, i) => ({ id: l, label: t(`atlasProject.level.${l}`), kbd: String(i + 1) }))}
          value={level}
          onChange={toLevel}
          disabled={key === null ? t("atlasProject.level.noProject") : null}
        />
        <CapLine laid={laid} name={selected?.label ?? null} />
      </>
    ),
    [crumbs, level, laid, selected, url, onUrl, key],
  );
  useToolbar(p.onToolbar, toolbar);
  useSlot(
    p.onFilters,
    useMemo(() => ({ nodes: canvas.nodeRows, edges: canvas.edgeRows }), [canvas]),
  );
  const inspector = useMemo(() => {
    if (selected?.kind !== "table" && selected?.kind !== "rpc") return null;
    const next = selected.kind === "table" ? drill(url, set, level, selected) : scenarioOf(url, set, selected);
    return (
      <div className="ah-row" data-node-actions="">
        <button
          type="button"
          className="ah-btn ah-btn--sm"
          {...(selected.kind === "table" ? { "data-atlas-open-table": "" } : { "data-atlas-show-scenario": "" })}
          disabled={!canWriteView(next)}
          onClick={() => {
            if (canWriteView(next)) onUrl(next, true);
          }}
        >
          {selected.kind === "table" ? t("atlasProject.openInDataModel") : t("atlasProject.showScenario")}
        </button>
      </div>
    );
  }, [selected, url, onUrl, set, level]);
  const stack = useStackPanel(url, onUrl, canvas, laid);
  const overlaid = useMemo(() => overlayInspector(selected, url, tasks, at), [selected, url, tasks, at]);
  const parts = useMemo(
    () =>
      inspector === null && overlaid === null ? null : (
        <>
          {inspector}
          {overlaid}
        </>
      ),
    [inspector, overlaid],
  );
  useSlot(p.onInspector, stack ?? parts);

  const onKey = (e: StageKey) => {
    const at = Number(pressedKey(e, ["1", "2", "3", "4"]) ?? 0) - 1;
    if (at >= 0 && !e.ctrlKey && !e.altKey && !e.metaKey) return toLevel(c4Levels[at] as C4Level) || c4Levels[at] === level;
    if (e.key === "Backspace" && !e.ctrlKey && !e.altKey && !e.metaKey) {
      const up = upPath(url.path);
      if (up !== null) onUrl(changedView(url, "path", { path: up }), true);
      return up !== null;
    }
    return false;
  };
  const nodeOf = (id: string | null) => (id === null ? null : (canvas.byRef.get(id) ?? null));
  const zoomTo = (dir: 1 | -1) => {
    const next = zoomStep(url.zoom, dir);
    if (next) onUrl(changedView(url, "zoom", { zoom: next }));
  };
  return (
    <CanvasStage
      label={t("atlasProject.project.label")}
      canvas={canvas}
      laid={laid}
      faces={faces}
      legend={legend}
      levels={bandLevels}
      level={url.zoom}
      onLevel={(id) => onUrl(changedView(url, "zoom", { zoom: id as ZoomLevel }))}
      onFit={() => onUrl(changedView(url, "zoom", { zoom: fitLevel(canvas.input as BandLayoutInput) }))}
      onSelect={(id) => {
        const next = selectedUrl(url, canvas, laid, id);
        if (next) onUrl(next);
      }}
      onOpen={(id) => {
        if (isStack(laid, id)) return onUrl(stackOpened(url));
        const n = nodeOf(id);
        const next = n === null ? null : drill(url, set, level, n);
        if (canWriteView(next)) onUrl(next, true);
      }}
      onKey={onKey}
      onZoom={zoomTo}
      onViewport={p.onViewport}
      url={url}
      onWrite={onUrl}
      empty={
        !known ? (
          <EmptyState icon="folder" title={t("atlasProject.noProject.title")}>
            {t("atlasProject.noProject.body", { key: key ?? "" })}
          </EmptyState>
        ) : !hasContainers ? (
          <EmptyState
            icon="project"
            title={t("atlasProject.empty.none.title", { name: projectName })}
            actions={
              <>
                <button type="button" className="ah-btn ah-btn--primary" data-open-landscape="" onClick={() => onUrl(opened({ ...defaultAtlasUrl("landscape"), project: url.project, org: url.org }), true)}>
                  {t("atlasProject.empty.none.landscape")}
                </button>
                <button type="button" className="ah-btn" data-atlas-home="" onClick={() => onUrl(opened({ ...defaultAtlasUrl(null), project: url.project, org: url.org }), true)}>
                  {t("atlasProject.empty.none.home")}
                  <Kbd>G A</Kbd>
                </button>
              </>
            }
          >
            {set.generation ? t("atlasProject.empty.none.body", { at: showMoment(set.generation.at), name: projectName }) : t("atlasProject.empty.none.bodyNoGeneration", { name: projectName })}
          </EmptyState>
        ) : level === "context" && !hasContext ? (
          <EmptyState
            icon="project"
            title={t("atlasProject.empty.context.title", { name: projectName })}
            actions={
              <button type="button" className="ah-btn ah-btn--primary" data-open-container="" onClick={() => toLevel("container")}>
                {t("atlasProject.empty.context.container")}
                <Kbd>2</Kbd>
              </button>
            }
          >
            {t("atlasProject.empty.context.body", { name: projectName })} <code className="ah-mono block whitespace-nowrap" data-fill-file="">{`tools/landscape/planned/${key ?? ""}.json`}</code>{" "}
            <code className="ah-mono block whitespace-nowrap" data-fill-command="">
              {"aghub atlas push --config <file> --write"}
            </code>
          </EmptyState>
        ) : level === "code" && laid.layout.nodes.length === 0 ? (
          <EmptyState icon="code" title={t("atlasProject.empty.code.title")}>
            {t("atlasProject.empty.code.body")}
          </EmptyState>
        ) : undefined
      }
    />
  );
}

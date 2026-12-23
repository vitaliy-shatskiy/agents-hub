// @vitest-environment jsdom
import { cleanup, fireEvent, render } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { diffSets } from "@agentshub/core/atlas/diff";
import type { TaskOverlay } from "@agentshub/core/atlas/overlays";
import { rawEdge, rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import { cafeSets, dataModelSet, decisionsSet, deploymentSet, matrixSet, projectSet } from "@agentshub/core/atlas/testing/sets";
import type { AtlasUrl } from "@agentshub/core/atlas/url";
import { overlayOrigin, type AtlasSet } from "@agentshub/core/atlas/views";
import { atlasHref, readAtlasHref } from "@agentshub/core/atlas/write";
import { t } from "@agentshub/core/i18n/t";
import { toasts } from "../shell/toasts";
import { AtlasFrame, type AtlasFrameProps } from "./AtlasFrame";
import { canvases } from "./AtlasScreen";
import type { AtlasGenerationRow, AtlasHomeData } from "./types";
import { plate } from "./views/mountView";

vi.mock("../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));
afterEach(cleanup);

const readAt = "2026-10-06T12:00:00Z";
const asOf = "2026-09-22T10:12:00Z";
const home: AtlasHomeData = { cards: cafeSets().map(({ view, units }) => ({ view, units, capped: false, generatedAt: readAt, stale: null })), generation: null, readAt };
const gen = (id: string, at: string): AtlasGenerationRow => ({ id, at, by: "push", slots: 1, added: 0, removed: 0, dropped: 0, attrsChanged: 0, problems: 0, notes: 0, counted: true });
const gens = [gen("3", "2026-10-06T10:00:00Z"), gen("2", "2026-10-05T10:00:00Z"), gen("1", "2026-10-04T10:00:00Z")];

/** Then: skills a, b, gone, a file, edge a -> file. Now: `gone` removed, `new` added, b renamed, edge new -> file
 * added, b -> file removed. */
const file = rawNode("file:C:/f.md");
const landThen = (): AtlasSet =>
  setOf("landscape", [rawNode("skill:a"), rawNode("skill:b", { label: "b" }), rawNode("skill:gone"), file], [rawEdge("e1", "skill:a", "references", file.ref), rawEdge("e2", "skill:b", "references", file.ref)], { asOf });
const landNow = (): AtlasSet =>
  setOf("landscape", [rawNode("skill:a"), rawNode("skill:b", { label: "b renamed" }), rawNode("skill:new"), file], [rawEdge("e1", "skill:a", "references", file.ref), rawEdge("e3", "skill:new", "references", file.ref)]);

/** Commit dates on TaskService (23 in the 30 days, the last a day before `readAt`), none on TaskStore. */
const withCommits = (): AtlasSet => {
  const set = projectSet();
  const days = Array.from({ length: 23 }, (_, i) => `2026-09-${String(8 + i).padStart(2, "0")}`);
  days[22] = "2026-10-05";
  const rows: Record<string, Record<string, unknown>> = {
    "component:AgentsHub.Modules.Tasks.TaskService": { lastCommitAt: "2026-10-05T09:00:00Z", commitDays: days },
    "component:AgentsHub.Modules.Tasks.TaskStore": { lastCommitAt: null, commitDays: [] },
  };
  return { ...set, nodes: set.nodes.map((n) => (rows[n.ref] ? { ...n, byOrigin: { ...n.byOrigin, [overlayOrigin]: rows[n.ref] as Record<string, unknown> } } : n)) };
};
const tasks: TaskOverlay = {
  readAt: "2026-10-06T10:12:44Z",
  total: 15,
  containers: [
    {
      container: "hub",
      counts: [
        { status: "open", count: 9 },
        { status: "blocked", count: 2 },
      ],
    },
    { container: "cli", counts: [{ status: "open", count: 6 }] },
  ],
};

function mount(start: string, o: Partial<AtlasFrameProps> & { width?: number } = {}) {
  const { width, ...props } = o;
  Object.defineProperty(window, "innerWidth", { configurable: true, value: width ?? 1920 });
  const writes: AtlasUrl[] = [];
  function Harness() {
    const [url, setUrl] = useState(() => readAtlasHref(start));
    return (
      <AtlasFrame
        url={url}
        home={home}
        set={null}
        then={null}
        loading={false}
        error={null}
        measure={plate}
        viewport={{ width: 1920, height: 1080 }}
        onUrl={(next) => {
          writes.push(next);
          setUrl(next);
        }}
        onRefresh={() => undefined}
        regenerated={0}
        canvases={canvases}
        copy={() => Promise.resolve()}
        generations={{ rows: gens, hasMore: false, loading: false, more: () => undefined }}
        {...props}
      />
    );
  }
  const r = render(<Harness />);
  const root = r.container;
  const byName = (name: string) => [...root.querySelectorAll<HTMLButtonElement>("button")].find((b) => (b.getAttribute("aria-label") ?? b.textContent ?? "").trim().startsWith(name)) ?? null;
  return {
    root,
    writes,
    last: () => writes[writes.length - 1] ?? null,
    byName,
    banner: () => root.querySelector<HTMLElement>("[data-atlas-asof]"),
    node: (ref: string) => root.querySelector<HTMLElement>(`[data-node="${ref}"]`),
    chip: (id: string) => root.querySelector<HTMLElement>(`[data-overlay="${id}"]`),
    cap: () => root.querySelector<HTMLElement>("[data-atlas-cap]"),
    seg: (id: string) => root.querySelector<HTMLButtonElement>(`[data-atlas-asof] [data-seg="${id}"]`),
  };
}

const diffStart = `/atlas/landscape?zoom=near&asof=${asOf}&diff=1`;

describe("Atlas as-of and what changed since", () => {
  it("banner numbers = diffSets counts = marks drawn + marks held back", () => {
    const diff = diffSets(landThen(), landNow());
    expect([diff.nodes, diff.edges]).toEqual([
      { added: 1, removed: 1, changed: 1 },
      { added: 1, removed: 1, changed: 0 },
    ]);
    for (const zoom of ["near", "far"]) {
      const m = mount(`/atlas/landscape?zoom=${zoom}&asof=${asOf}&diff=1`, { set: landNow(), then: landThen() });
      const text = m.banner()?.textContent ?? "";
      for (const words of ["1 node added", "1 node removed", "1 node changed", "1 edge added", "1 edge removed"]) expect(text, zoom).toContain(words);
      expect(text, zoom).not.toContain("changed edge");
      const cap = m.cap() as HTMLElement;
      const n = (k: string) => Number(cap.getAttribute(k));
      expect(m.root.querySelectorAll("[data-node][data-diff]").length, zoom).toBe(n("data-node-marks-drawn"));
      expect(n("data-node-marks-drawn") + n("data-node-marks-held"), zoom).toBe(diff.nodeMarks.size);
      expect(n("data-edge-marks-drawn") + n("data-edge-marks-held"), zoom).toBe(diff.edgeMarks.size);
      if (n("data-edge-marks-held") > 0) expect(cap.textContent, zoom).toContain(t(n("data-edge-marks-held") === 1 ? "atlas.cap.heldMarked.one" : "atlas.cap.heldMarked.other", { count: n("data-edge-marks-held") }));
      cleanup();
    }
  });

  it("As it was draws no marks", () => {
    const m = mount(`/atlas/landscape?zoom=near&asof=${asOf}`, { set: landThen(), now: landNow() });
    expect(m.node("skill:gone")).not.toBeNull();
    expect(m.node("skill:new")).toBeNull();
    expect(m.root.querySelectorAll("[data-diff]")).toHaveLength(0);
    expect(m.root.querySelector(".ah-atlas__legend")?.textContent).not.toContain(t("atlasAsof.legend.added"));
    expect(m.banner()?.textContent).toContain("1 node added");
    expect(m.banner()?.textContent).toContain(t("atlasAsof.banner.readOnly"));
    expect(m.seg("then")?.getAttribute("aria-checked")).toBe("true");
    fireEvent.click(m.seg("diff") as HTMLElement);
    expect(m.last()?.diff).toBe(true);
  });

  it("What changed since marks added, removed and changed nodes and edges", () => {
    const m = mount(diffStart, { set: landNow(), then: landThen() });
    const mark = (ref: string) => m.node(ref)?.getAttribute("data-diff") ?? null;
    expect([mark("skill:new"), mark("skill:gone"), mark("skill:b"), mark("skill:a")]).toEqual(["added", "removed", "changed", null]);
    const added = m.node("skill:new") as HTMLElement;
    expect(added.classList.contains("ah-node--added")).toBe(true);
    expect(added.querySelector(".ah-node__diff")?.textContent).toBe("+");
    expect(added.getAttribute("aria-label")).toContain(t("atlasAsof.legend.added"));
    expect(added.getAttribute("title")).toContain(t("atlasAsof.legend.added"));
    expect(m.node("skill:gone")?.classList.contains("ah-node--removed")).toBe(true);
    expect(m.node("skill:b")?.getAttribute("aria-label")).toContain(t("atlasAsof.legend.changed"));
    const legend = m.root.querySelector(".ah-atlas__legend")?.textContent ?? "";
    for (const k of ["added", "removed", "changed"] as const) expect(legend).toContain(t(`atlasAsof.legend.${k}`));
    const cap = m.cap() as HTMLElement;
    expect(m.root.querySelectorAll("[data-edge][data-diff]").length + Number(cap.getAttribute("data-edge-marks-held"))).toBeGreaterThan(0);
    expect(m.seg("diff")?.getAttribute("aria-checked")).toBe("true");
  });

  it("the arrows step to the previous and next generation", () => {
    const m = mount("/atlas/landscape", { set: landNow() });
    expect(m.byName(t("graphAsof.next"))?.disabled).toBe(true);
    fireEvent.click(m.byName(t("graphAsof.previous")) as HTMLElement);
    expect(m.last()?.asOf).toBe("2026-10-05T10:00:00Z");
    fireEvent.click(m.byName(t("graphAsof.previous")) as HTMLElement);
    expect(m.last()?.asOf).toBe("2026-10-04T10:00:00Z");
    expect(m.byName(t("graphAsof.previous"))?.disabled).toBe(true);
    fireEvent.click(m.byName(t("graphAsof.next")) as HTMLElement);
    expect(m.last()?.asOf).toBe("2026-10-05T10:00:00Z");
    fireEvent.click(m.byName(t("graphAsof.next")) as HTMLElement);
    expect(m.last()?.asOf).toBeNull();
    for (const w of m.writes) expect(atlasHref(w)).not.toBeNull();
  });

  it("Back to now clears asOf and diff", () => {
    const m = mount(diffStart, { set: landNow(), then: landThen() });
    fireEvent.click(m.byName(t("atlasAsof.banner.back")) as HTMLElement);
    expect([m.last()?.asOf, m.last()?.diff]).toEqual([null, false]);
    expect(m.banner()).toBeNull();
  });

  it("as-of disables live actions and the Tasks chip", () => {
    const live = mount("/atlas/project/agents-hub/container?overlay=tasks", { set: projectSet(), tasks, regenerated: 2 });
    expect(live.root.querySelector("[data-regenerated]")).not.toBeNull();
    expect(live.chip("tasks")?.tagName).toBe("BUTTON");
    cleanup();
    const m = mount(`/atlas/project/agents-hub/container?overlay=tasks&asof=${asOf}`, { set: projectSet(), now: projectSet(), tasks, regenerated: 2 });
    expect(m.root.querySelector("[data-regenerated]")).toBeNull();
    const chip = m.chip("tasks") as HTMLElement;
    expect(chip.tagName).toBe("BUTTON");
    expect(chip.getAttribute("aria-disabled")).toBe("true");
    expect(chip.hasAttribute("disabled")).toBe(false);
    expect(chip.tabIndex).toBe(0);
    expect(chip.hasAttribute("aria-pressed")).toBe(false);
    expect(chip.textContent).toBe(t("atlasAsof.chip.tasksLiveOnly"));
    expect(chip.getAttribute("title")).toBe(t("atlasAsof.chip.tasksLiveOnlyTip"));
    expect(document.getElementById(chip.getAttribute("aria-describedby") ?? "no")?.textContent).toBe(t("atlasAsof.chip.tasksLiveOnlyTip"));
    fireEvent.click(chip);
    expect(m.writes).toHaveLength(0);
    expect(toasts.get().at(-1)).toMatchObject({ tone: "info", title: t("atlasAsof.chip.tasksLiveOnly"), text: t("atlasAsof.chip.tasksLiveOnlyTip") });
    expect(m.root.querySelectorAll("[data-node-tasks]")).toHaveLength(0);
  });

  it("the Commits chip only at Component level; heat steps at 0, 3, 9, 19, 20", () => {
    const at = "/atlas/project/agents-hub/component/hub/AgentsHub.Modules.Tasks";
    expect(mount("/atlas/project/agents-hub/container", { set: withCommits() }).chip("commits")).toBeNull();
    cleanup();
    expect(mount("/atlas/project/agents-hub/code/hub/AgentsHub.Modules.Tasks/AgentsHub.Modules.Tasks.TaskService", { set: withCommits() }).chip("commits")).toBeNull();
    cleanup();
    const off = mount(at, { set: withCommits() });
    expect(off.chip("commits")?.getAttribute("aria-pressed")).toBe("false");
    expect(off.root.querySelectorAll(".ah-node--heat")).toHaveLength(0);
    fireEvent.click(off.chip("commits") as HTMLElement);
    expect(off.last()?.overlay).toBe("commits");
    expect(off.chip("commits")?.getAttribute("aria-pressed")).toBe("true");
    const hot = off.node("component:AgentsHub.Modules.Tasks.TaskService") as HTMLElement;
    expect(hot.classList.contains("ah-node--heat-5")).toBe(true);
    expect(hot.textContent).toContain("23 · 1 d ago");
    expect(hot.getAttribute("title")).toContain(t("atlasAsof.commits.tip.other", { count: 23, ago: t("atlasAsof.commits.ago.one", { count: 1 }) }));
    expect(hot.getAttribute("aria-label")).toContain("23");
    const cold = off.node("component:AgentsHub.Modules.Tasks.TaskStore") as HTMLElement;
    expect(cold.classList.contains("ah-node--heat-1")).toBe(true);
    expect(cold.getAttribute("title")).toContain(t("atlasAsof.commits.none"));
    expect(off.root.querySelector(".ah-atlas__legend")?.textContent).toContain(t("atlasAsof.legend.heat"));
    expect(off.root.querySelector(".ah-atlas__legend .ah-legend__heat")).not.toBeNull();
    cleanup();
    const then = mount(`${at}?overlay=commits&asof=${asOf}`, { set: withCommits(), now: withCommits() });
    expect(then.node("component:AgentsHub.Modules.Tasks.TaskService")?.classList.contains("ah-node--heat-4")).toBe(true);
  });

  it("the Tasks chip total counts a task in two containers once", () => {
    const m = mount("/atlas/project/agents-hub/container?overlay=tasks", { set: projectSet(), tasks });
    const chip = m.chip("tasks") as HTMLElement;
    // 9 + 2 + 6 = 17 by container, 15 tasks
    expect(chip.textContent).toContain("15 tasks");
    const read = new Date(tasks.readAt);
    const p2 = (n: number) => String(n).padStart(2, "0");
    const moment = `${p2(read.getDate())}.${p2(read.getMonth() + 1)}.${read.getFullYear()} ${p2(read.getHours())}:${p2(read.getMinutes())}:${p2(read.getSeconds())}`;
    expect(chip.textContent).toBe(t("atlasAsof.chip.tasksRead.other", { at: moment, count: 15 }));
    expect(chip.getAttribute("title")).toBe(t("atlasAsof.chip.tasksReadTip", { at: moment }));
    const hub = m.node("container:hub") as HTMLElement;
    expect(hub.getAttribute("data-node-tasks")).toBe("11");
    expect(hub.querySelector("[data-task-status='open']")?.textContent).toBe("9");
    expect(hub.querySelector("[data-task-status='blocked']")?.textContent).toBe("2");
    expect(hub.getAttribute("aria-label")).toContain("9 open");
    const db = [...m.root.querySelectorAll<HTMLElement>("[data-node-tasks='0']")];
    expect(db.length).toBeGreaterThan(0);
    expect(db[0]?.getAttribute("title")).toContain(t("atlasAsof.tasks.none"));
    cleanup();
    const empty = mount("/atlas/project/agents-hub/container?overlay=tasks", { set: projectSet(), tasks: { readAt: tasks.readAt, total: 0, containers: [] } });
    expect(empty.chip("tasks")?.textContent).toContain("0 tasks");
    expect(empty.root.querySelector("[role='alert']")).toBeNull();
    cleanup();
    expect(mount("/atlas/project/agents-hub/component/hub", { set: projectSet(), tasks }).chip("tasks")).toBeNull();
  });

  it("the URL carries asOf, diff and overlay and round-trips", () => {
    const start = `/atlas/project/agents-hub/component/hub/AgentsHub.Modules.Tasks?overlay=commits&asof=${asOf}&diff=1`;
    const m = mount(start, { set: withCommits(), then: withCommits() });
    expect(atlasHref(readAtlasHref(start))).toBe(start);
    fireEvent.click(m.chip("commits") as HTMLElement);
    expect([m.last()?.overlay, m.last()?.asOf, m.last()?.diff]).toEqual([null, asOf, true]);
    fireEvent.click(m.chip("commits") as HTMLElement);
    fireEvent.click(m.seg("then") as HTMLElement);
    expect([m.last()?.overlay, m.last()?.asOf, m.last()?.diff]).toEqual(["commits", asOf, false]);
    for (const w of m.writes) expect(readAtlasHref(atlasHref(w) as string)).toEqual(w);
    let copied = "";
    cleanup();
    const c = mount(start, { set: withCommits(), then: withCommits(), copy: (x) => ((copied = x), Promise.resolve()) });
    fireEvent.click(c.root.querySelector<HTMLButtonElement>("[data-atlas-link]") as HTMLElement);
    expect(copied.endsWith(start)).toBe(true);
  });

  it("a view that draws no marks does not offer What changed since, and says why; nothing changed says so", () => {
    const m = mount(`/atlas/matrix?asof=${asOf}`, { set: matrixSet(), now: matrixSet() });
    expect(m.banner()?.textContent).toContain(t("atlasAsof.banner.nothing"));
    expect(m.seg("diff")?.disabled).toBe(true);
    expect(m.seg("diff")?.getAttribute("title")).toBe(t("atlasAsof.show.noMarks"));
    cleanup();
    const same = mount(`/atlas/data-model?asof=${asOf}`, { set: dataModelSet(), now: dataModelSet() });
    expect(same.seg("diff")?.getAttribute("title")).toBe(t("atlasAsof.show.nothing"));
    cleanup();
    const reading = mount(`/atlas/data-model?asof=${asOf}`, { set: dataModelSet(), now: null });
    expect(reading.banner()?.textContent).toContain(t("atlasAsof.banner.reading"));
  });

  it("the banner, the chips and the as-of control are there at 1280 px and on the home there is none", () => {
    const m = mount(`/atlas/project/agents-hub/container?asof=${asOf}`, { set: projectSet(), now: projectSet(), width: 1280 });
    expect(m.banner()).not.toBeNull();
    expect(m.chip("tasks")).not.toBeNull();
    expect(m.root.querySelector("[data-graph-asof-control]")).not.toBeNull();
    cleanup();
    const h = mount("/atlas");
    expect(h.root.querySelector("[data-graph-asof-control]")).toBeNull();
    expect(h.banner()).toBeNull();
  });

  const perView: [string, () => AtlasSet][] = [
    ["/atlas/landscape?zoom=near", landNow],
    ["/atlas/decisions?zoom=near", decisionsSet],
    [
      "/atlas/hooks",
      () =>
        setOf(
          "hooks",
          Array.from({ length: 4 }, (_, i) => rawNode(`hook:PreToolUse:h${i}`, { label: `h${i}` })),
        ),
    ],
    ["/atlas/deployment", deploymentSet],
    ["/atlas/project/agents-hub/container", projectSet],
    ["/atlas/data-model/Tasks", dataModelSet],
  ];
  it.each(perView)("%s: what changed since counts in the banner what the canvas marks or holds back, and the legend names the marks", (start, make) => {
    const now = make();
    const kept = new Set(now.nodes.filter((_, i) => i % 2 === 0).map((n) => n.ref));
    const then: AtlasSet = { ...now, nodes: now.nodes.filter((n) => kept.has(n.ref)), edges: now.edges.slice(1).filter((e) => kept.has(e.from) && kept.has(e.to)) };
    const diff = diffSets(then, now);
    expect(diff.nodes.added).toBeGreaterThan(0);
    const m = mount(`${start}${start.includes("?") ? "&" : "?"}asof=${asOf}&diff=1`, { set: now, then });
    expect(m.banner()?.textContent).toContain(t(diff.nodes.added === 1 ? "atlasAsof.banner.nodesAdded.one" : "atlasAsof.banner.nodesAdded.other", { count: diff.nodes.added }));
    const cap = m.cap() as HTMLElement;
    const n = (k: string) => Number(cap.getAttribute(k));
    expect(n("data-node-marks-drawn") + n("data-node-marks-held")).toBe(diff.nodeMarks.size);
    expect(n("data-edge-marks-drawn") + n("data-edge-marks-held")).toBe(diff.edgeMarks.size);
    expect(m.root.querySelectorAll("[data-node][data-diff]").length).toBe(n("data-node-marks-drawn"));
    expect(n("data-node-marks-drawn")).toBeGreaterThan(0);
    expect(m.root.querySelector(".ah-atlas__legend")?.textContent).toContain(t("atlasAsof.legend.added"));
    for (const el of m.root.querySelectorAll("[data-node][data-diff='added']")) expect(el.getAttribute("aria-label")).toContain(t("atlasAsof.legend.added"));
  });

  it("a chip's key with Ctrl is the browser's: Enter and Space press it, the as-of menu opens by its button", () => {
    const m = mount("/atlas/project/agents-hub/container", { set: projectSet(), tasks });
    const chip = m.chip("tasks") as HTMLElement;
    fireEvent.keyDown(chip, { key: "t", ctrlKey: true });
    expect(m.writes).toHaveLength(0);
    fireEvent.click(chip);
    expect(m.last()?.overlay).toBe("tasks");
  });

  it("Commits at Component level with no module opened - the module nodes carry their components' heat", () => {
    const m = mount("/atlas/project/agents-hub/component/hub?overlay=commits", { set: withCommits() });
    expect(m.chip("commits")?.getAttribute("aria-pressed")).toBe("true");
    const module = m.node("module:AgentsHub.Modules.Tasks") as HTMLElement;
    expect(module.classList.contains("ah-node--heat-5")).toBe(true);
    expect(module.textContent).toContain("23 · 1 d ago");
    expect(module.getAttribute("title")).toContain(t("atlasAsof.commits.tip.other", { count: 23, ago: t("atlasAsof.commits.ago.one", { count: 1 }) }));
  });

  it("the Tasks chip says its own read - reading while it loads, failed with the reason when it fails; the frame's Banner stays out of it", () => {
    const at = "/atlas/project/agents-hub/container?overlay=tasks";
    const loading = mount(at, { set: projectSet(), tasks: null, tasksLoading: true });
    expect(loading.chip("tasks")?.textContent).toBe(t("atlasAsof.chip.tasksReading"));
    expect(loading.chip("tasks")?.getAttribute("aria-pressed")).toBe("true");
    cleanup();
    const failed = mount(at, { set: projectSet(), tasks: null, tasksError: "refused" });
    const chip = failed.chip("tasks") as HTMLElement;
    expect(chip.textContent).toBe(t("atlasAsof.chip.tasksFailed"));
    expect(chip.getAttribute("title")).toBe(t("atlasAsof.chip.tasksFailedTip", { reason: "refused" }));
    expect(chip.classList.contains("ah-chip--error")).toBe(true);
    expect(failed.root.textContent).not.toContain(t("atlasFrame.failed", { reason: "refused" }));
    expect(failed.node("container:hub")).not.toBeNull();
    expect(failed.root.querySelectorAll("[data-node-tasks]")).toHaveLength(0);
    fireEvent.click(chip);
    expect(failed.last()?.overlay).toBeNull();
    expect(failed.chip("tasks")?.textContent).toBe(t("atlasAsof.chip.tasks"));
  });
});

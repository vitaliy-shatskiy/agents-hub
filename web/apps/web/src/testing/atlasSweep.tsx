// Test code only. It sits outside atlas/**, so the Atlas's import guard keeps reading production files only.
import { cleanup, fireEvent, render } from "@testing-library/react";
import { useState } from "react";
import { beforeAll, expect, vi } from "vitest";
import { rawEdge, rawNode, row, setOf } from "@agentshub/core/atlas/testing/build";
import { cafeSets, dataModelSet, decisionsSet, deploymentSet, matrixSet, projectSet, scenarioSet } from "@agentshub/core/atlas/testing/sets";
import type { AtlasUrl } from "@agentshub/core/atlas/url";
import type { AtlasSet, AtlasViewId } from "@agentshub/core/atlas/views";
import { atlasHref, readAtlasHref } from "@agentshub/core/atlas/write";
import { isStackRef } from "@agentshub/core/atlas/selection";
import { t } from "@agentshub/core/i18n/t";
import { AtlasFrame } from "../atlas/AtlasFrame";
import { canvases } from "../atlas/AtlasScreen";
import type { AtlasCanvases, AtlasHitGroup, AtlasHomeData } from "../atlas/types";
import { plate } from "../atlas/views/mountView";

const at = "2026-10-10T12:05:00Z";
export const home: AtlasHomeData = { cards: cafeSets().map(({ view, units }) => ({ view, units, capped: false, generatedAt: at, stale: null })), generation: null, readAt: at };
const pad = (i: number) => String(i).padStart(2, "0");
export const of = (key: string) => ({ projectKeys: [key] });
export const comp = (key: string, ns: string, name: string, project: string) =>
  rawNode(`component:${ns}.${name}`, { ...of(key), label: name, attrs: [row("parser:c4", { kind: "class", namespace: ns, project, registered: true, methods: [], methodsTotal: 0 })] });

/** Ten skills and ten instruction files (a plain file is left off the landscape); skill s<i> references i files,
 * so s9 is the most connected and Far stacks s0 to s6. */
/** `also`: nodes another view opens here (the landscape's set holds the hooks too). */
const land = (also: readonly string[] = []): AtlasSet => {
  const files = [...Array.from({ length: 10 }, (_, i) => rawNode(`claude-md:C:/f${i}.md`)), ...also.map((ref) => rawNode(ref))];
  const skills = Array.from({ length: 10 }, (_, i) => rawNode(`skill:s${i}`));
  const edges = skills.flatMap((s, i) => files.slice(0, i).map((f, j) => rawEdge(`e${i}-${j}`, s.ref, "references", f.ref)));
  return setOf("landscape", [...skills, ...files], edges);
};
const manyHooks = (): AtlasSet =>
  setOf(
    "hooks",
    Array.from({ length: 12 }, (_, i) => rawNode(`hook:PreToolUse:h${pad(i)}`, { label: `h${i}` })),
  );
/** Effect and implementation are the server's own words (`effect` is a free string): capitals, spaces, commas. */
const wordyHooks = (): AtlasSet =>
  setOf(
    "hooks",
    ["add_context", "Block", "deny, then log", "observe"].map((effect, i) =>
      rawNode(`hook:PreToolUse:w${i}`, { label: `w${i}`, attrs: [row("parser:settings-hooks", { event: "PreToolUse", order: i + 1, matcher: "Bash", budgetMs: 100, effect, impl: i % 2 === 0 ? "script" : "host" }, "settings.json", i + 1)] }),
    ),
  );
/** Two effects one dash apart: "observe" and "-observe". */
const dashHooks = (): AtlasSet =>
  setOf(
    "hooks",
    ["observe", "-observe"].map((effect, i) =>
      rawNode(`hook:PreToolUse:d${i}`, { label: `d${i}`, attrs: [row("parser:settings-hooks", { event: "PreToolUse", order: i + 1, matcher: "Bash", budgetMs: 100, effect, impl: "script" }, "settings.json", i + 1)] }),
    ),
  );
const manyFacts = (): AtlasSet =>
  setOf(
    "deployment",
    Array.from({ length: 20 }, (_, i) => rawNode(`directory:C:/d${pad(i)}`)),
  );
/** Twelve containers of one project: Far stacks nine of them. */
const manyContainers = (): AtlasSet =>
  setOf(
    "project",
    Array.from({ length: 12 }, (_, i) => rawNode(`container:c${pad(i)}`, { ...of("many"), label: `c${pad(i)}` })),
  );
/** Keys that hold "/": the container src/hub, the module Hub/Tasks. */
const slashed = (): AtlasSet => setOf("project", [rawNode("container:src/hub", { ...of("sl"), label: "hub" }), comp("sl", "Hub/Tasks", "Service", "src/hub"), comp("sl", "Hub/Tasks", "Store", "src/hub")], []);
/** A module over two containers (one component in a-first, two in hub) and a module no container names. */
export const spread = (): AtlasSet =>
  setOf("project", [
    rawNode("container:a-first", { ...of("spread"), label: "a-first" }),
    rawNode("container:hub", { ...of("spread"), label: "hub" }),
    comp("spread", "M.Shared", "One", "a-first"),
    comp("spread", "M.Shared", "Two", "hub"),
    comp("spread", "M.Shared", "Three", "hub"),
    comp("spread", "M.Orphan", "Lost", "nowhere"),
  ]);
/** Components in the global namespace beside a named module. */
const globalNs = (): AtlasSet => setOf("project", [rawNode("container:hub", { ...of("glob"), label: "hub" }), comp("glob", "", "Program", "hub"), comp("glob", "", "Startup", "hub"), comp("glob", "Hub.Tasks", "Service", "hub")]);
const projects: Record<string, () => AtlasSet> = { many: manyContainers, sl: slashed, spread, glob: globalNs };

/** A view added to `canvases` without a row here fails sweep.test.tsx's first test. */
export const fixtures: Record<AtlasViewId, { set: (url: AtlasUrl) => AtlasSet; base: string; starts: string[] }> = {
  landscape: {
    set: (u) => land(u.node !== null && u.node.startsWith("hook:") ? [u.node] : []),
    base: "/atlas/landscape",
    starts: ["/atlas/landscape", "/atlas/landscape?zoom=middle", "/atlas/landscape?zoom=near&node=skill:s3", "/atlas/landscape?asof=2026-10-01T08:00:00Z"],
  },
  decisions: { set: decisionsSet, base: "/atlas/decisions", starts: ["/atlas/decisions", "/atlas/decisions?zoom=near&only=uncited"] },
  hooks: { set: (u) => (u.org === "words" ? wordyHooks() : u.org === "dashes" ? dashHooks() : manyHooks()), base: "/atlas/hooks", starts: ["/atlas/hooks?zoom=far", "/atlas/hooks", "/atlas/hooks?org=words"] },
  deployment: { set: (u) => (u.org === "many" ? manyFacts() : deploymentSet()), base: "/atlas/deployment", starts: ["/atlas/deployment?zoom=far&org=many", "/atlas/deployment", "/atlas/deployment?only=mismatch"] },
  project: {
    set: (u) => (projects[u.path[0] ?? ""] ?? projectSet)(),
    base: "/atlas/project/agents-hub/container",
    starts: [
      "/atlas/project",
      "/atlas/project/agents-hub",
      "/atlas/project/nobody/container",
      "/atlas/project/many/container?zoom=far",
      "/atlas/project/spread/component",
      "/atlas/project/glob/component",
      "/atlas/project/glob/component/hub/hub",
      "/atlas/project/agents-hub/container?node=container:hub",
      "/atlas/project/agents-hub/component",
      "/atlas/project/agents-hub/component/hub",
      "/atlas/project/agents-hub/component/hub?overlay=commits",
      "/atlas/project/agents-hub/container?overlay=tasks",
      "/atlas/project/agents-hub/component/hub/AgentsHub.Modules.Tasks",
      "/atlas/project/agents-hub/code/hub/AgentsHub.Modules.Tasks/AgentsHub.Modules.Tasks.TaskService?node=rpc:Tasks/Add",
      "/atlas/project/agents-hub/code",
      "/atlas/project/sl/code/src%2Fhub/Hub%2FTasks/Hub%2FTasks.Service",
    ],
  },
  "data-model": { set: dataModelSet, base: "/atlas/data-model", starts: ["/atlas/data-model", "/atlas/data-model/Tasks", "/atlas/data-model/Nope", "/atlas/data-model?table=table:repo@ubt_Task"] },
  matrix: {
    set: matrixSet,
    base: "/atlas/matrix",
    starts: [
      "/atlas/matrix",
      "/atlas/matrix/packages",
      "/atlas/matrix?row=solution-project:repo/App.csproj&col=solution-project:repo/A.csproj",
      "/atlas/matrix?row=solution-project:repo/A.csproj&col=solution-project:repo/B.csproj&only=cycles",
    ],
  },
  dynamic: { set: () => scenarioSet(), base: "/atlas/dynamic/push", starts: ["/atlas/dynamic", "/atlas/dynamic/push?step=30", "/atlas/dynamic/nope", "/atlas/dynamic/refresh"] },
};
export const registered = Object.keys(canvases) as AtlasViewId[];

/** A write the one writer refuses (it throws inside a handler) is caught off the window. */
export function mountAtlas(start: string, o: { width?: number; canvases?: AtlasCanvases; set?: AtlasSet; then?: AtlasSet | null; search?: readonly AtlasHitGroup[] | null } = {}) {
  Object.defineProperty(window, "innerWidth", { configurable: true, value: o.width ?? 1920 });
  const writes: { url: AtlasUrl; push: boolean }[] = [];
  const refused: string[] = [];
  const onError = (e: ErrorEvent) => {
    const error: unknown = e.error;
    refused.push(error instanceof Error ? error.message : e.message);
    e.preventDefault();
  };
  window.addEventListener("error", onError);
  const quiet = vi.spyOn(console, "error").mockImplementation((...a: unknown[]) => void refused.push(a.map(String).join(" ")));
  function Harness() {
    const [url, setUrl] = useState(() => readAtlasHref(start));
    const fx = url.view === null ? null : fixtures[url.view];
    return (
      <AtlasFrame
        url={url}
        home={home}
        set={fx === null ? null : (o.set ?? fx.set(url))}
        then={o.then ?? null}
        search={o.search ?? null}
        loading={false}
        error={null}
        measure={plate}
        viewport={{ width: 1920, height: 1080 }}
        onUrl={(next, push = false) => {
          writes.push({ url: next, push });
          setUrl(next);
        }}
        onRefresh={() => undefined}
        regenerated={0}
        canvases={o.canvases ?? canvases}
        copy={() => Promise.resolve()}
      />
    );
  }
  const r = render(<Harness />);
  const root = r.container;
  return {
    root,
    writes,
    refused,
    last: () => writes[writes.length - 1]?.url ?? null,
    hrefs: () => writes.map((w) => atlasHref(w.url) ?? `REFUSED ${JSON.stringify(w.url.path)} ${w.url.node}`),
    stage: () => root.querySelector<HTMLElement>("[data-atlas-stage]"),
    nodes: () => [...root.querySelectorAll<HTMLElement>("[data-node]")],
    stack: () => [...root.querySelectorAll<HTMLElement>("[data-node]")].find((n) => n.dataset.count !== undefined) ?? null,
    right: () => root.querySelector<HTMLElement>(".ah-atlas__right"),
    button: (name: string) => [...root.querySelectorAll<HTMLButtonElement>("button")].find((b) => (b.getAttribute("aria-label") ?? b.textContent ?? "").startsWith(name)) ?? null,
    done: () => {
      window.removeEventListener("error", onError);
      quiet.mockRestore();
      r.unmount();
    },
  };
}
export type Mounted = ReturnType<typeof mountAtlas>;

/** A worker's first page compiles lazy modules and the views, past the test timeout on a loaded machine; one page
 * of each view named, and each start with a node selected, pays that once per file. */
export function warmUp(views: readonly AtlasViewId[]) {
  for (const view of views)
    for (const start of [fixtures[view].base, ...fixtures[view].starts]) {
      const m = mountAtlas(start);
      selectFirst(m);
      m.done();
    }
}

/** One `beforeAll` per view, so each stays under the hook timeout. */
export function warmUpEach(views: readonly AtlasViewId[]) {
  for (const view of views) beforeAll(() => warmUp([view]));
}

export function resetPage() {
  cleanup();
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
}

export function roundTrips(m: Mounted, where: string) {
  expect(m.refused, where).toEqual([]);
  for (const w of m.writes) expect(atlasHref(w.url), `${where}: ${JSON.stringify(w.url.path)} node=${w.url.node}`).not.toBeNull();
}

const controls = "button, input, select, [role='radio'], [role='gridcell'], [role='columnheader'], [role='rowheader'], [data-node], [data-cell], [data-step], [tabindex]";
export function fireEverything(m: Mounted, where: string) {
  for (let i = 0; i < 300; i++) {
    const el = m.root.querySelectorAll<HTMLElement>(controls)[i];
    if (!el) break;
    if (el instanceof HTMLSelectElement) for (const o of [...el.options]) fireEvent.change(el, { target: { value: o.value } });
    else fireEvent.click(el);
    const again = m.root.querySelectorAll<HTMLElement>(controls)[i];
    if (again?.hasAttribute("data-node")) fireEvent.keyDown(again, { key: "Enter" });
    roundTrips(m, `${where} control ${i} <${el.tagName.toLowerCase()} ${el.getAttribute("aria-label") ?? el.dataset.node ?? el.textContent?.slice(0, 30) ?? ""}>`);
  }
}
export const keys = ["1", "2", "3", "4", "+", "-", "f", "F", "Backspace", "Enter", "ArrowRight", "ArrowDown", " "];

export const nothing = () => t("atlasFrame.nothingSelected");

export const says = (m: Mounted) => m.right()?.dataset.selected ?? "";
export const named = (u: AtlasUrl): string =>
  u.node !== null ? (isStackRef(u.node) ? `stack:${u.node}` : u.view === null ? `card:${u.node}` : `node:${u.node}`) : u.row !== null || u.col !== null ? `cell:${u.row ?? ""}|${u.col ?? ""}` : u.step !== null ? `step:${u.step}` : "";
export const live = (el: HTMLElement) => !(el as HTMLButtonElement).disabled && el.getAttribute("aria-disabled") !== "true";
export const selectFirst = (m: Mounted) => {
  const n = m.stage()?.querySelector<HTMLElement>("[data-node], [data-cell], [data-step]");
  if (n) fireEvent.click(n);
};
/** After every click that wrote, the address reads back and what the resolver says is selected is what the address
 * names. */
export function eachAlone(start: string, pick: string, o: Parameters<typeof mountAtlas>[1] = {}, prepare: (m: Mounted) => void = () => undefined): number {
  const first = mountAtlas(start, o);
  const mounted = first.writes.length;
  prepare(first);
  const count = first.root.querySelectorAll(pick).length;
  // When `prepare` wrote an address, later pages open at it (one render instead of mount and click) and first prove
  // it is the same page. A write made on mount is not prepare's.
  const prepared = first.writes.length > mounted ? atlasHref(first.last() as AtlasUrl) : null;
  const made = { says: says(first), count };
  let fired = 0;
  // A page a click left unchanged is still fresh, so the next control takes it.
  const open = (): Mounted => {
    const m = mountAtlas(prepared ?? start, o);
    if (prepared === null) prepare(m);
    else expect({ says: says(m), count: m.root.querySelectorAll(pick).length }, `${start} opened at ${prepared}`).toEqual(made);
    return m;
  };
  let page: Mounted | null = first;
  for (let i = 0; i < count; i++) {
    const m: Mounted = page ?? open();
    const html = document.body.innerHTML;
    const el = m.root.querySelectorAll<HTMLElement>(pick)[i];
    const before: number = m.writes.length;
    if (el && live(el)) {
      fireEvent.click(el);
      fired++;
    }
    const where = `${start} <${el?.tagName.toLowerCase()} ${el?.getAttribute("aria-label") ?? el?.getAttribute("title") ?? el?.textContent?.slice(0, 30) ?? ""}>`;
    roundTrips(m, where);
    if (m.writes.length > before) expect(says(m), where).toBe(named(m.last() as AtlasUrl));
    const fresh: boolean = m.writes.length === before && document.body.innerHTML === html;
    if (!fresh) m.done();
    page = fresh ? m : null;
  }
  page?.done();
  return fired;
}
export const rowsOf = (m: Mounted) => [...(m.right()?.querySelectorAll<HTMLElement>("[data-connections] .ah-links__row") ?? [])];

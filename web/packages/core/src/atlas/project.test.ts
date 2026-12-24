import { describe, expect, it } from "vitest";
import { layoutBands, type BandLayoutInput } from "../layout/bands";
import { nodeCommits } from "./overlays";
import { deriveProject } from "./project";
import { projectSet } from "./testing/sets";
import { cardCounts } from "./units";
import { defaultAtlasUrl } from "./url";
import { overlayOrigin, type AtlasNode } from "./views";

const ctx = { viewport: { width: 1920, height: 1080 }, diff: null };
const at = (...path: string[]) => deriveProject(projectSet(), { ...defaultAtlasUrl("project"), path }, ctx);
const input = (r: ReturnType<typeof deriveProject>) => r.canvas.input as BandLayoutInput;
const ids = (r: ReturnType<typeof deriveProject>) =>
  input(r)
    .nodes.map((n) => n.id)
    .sort();
const bandOf = (r: ReturnType<typeof deriveProject>, id: string) => {
  const n = input(r).nodes.find((x) => x.id === id);
  return input(r).groups.find((g) => g.id === n?.group)?.band;
};
const TASKS = "AgentsHub.Modules.Tasks";

describe("deriveProject: the Container level draws every container", () => {
  it("a container no other container calls or uses sits in the middle; callers left and used ones right are still drawn", () => {
    // the hub only calls and the db is only used, so the middle holds only the eval tool
    const s = projectSet();
    const set = { ...s, nodes: [...s.nodes, { ...(s.nodes.find((n) => n.ref === "container:db") as AtlasNode), ref: "container:eval", key: "eval", label: "eval" }], edges: s.edges.filter((e) => e.id !== "2") };
    const r = deriveProject(set, { ...defaultAtlasUrl("project"), path: ["agents-hub", "container"] }, ctx);
    expect(ids(r)).toEqual(["container:cli", "container:db", "container:eval", "container:hub"]);
    expect([bandOf(r, "container:hub"), bandOf(r, "container:eval"), bandOf(r, "container:db")]).toEqual([0, 1, 2]);
  });
});

describe("deriveProject", () => {
  it("Context -> Container -> Component -> Code by the path; the breadcrumb is the path", () => {
    const context = at("agents-hub");
    expect(context.level).toBe("context");
    expect(context.crumbs).toEqual([{ id: "0", label: "Agents Hub", path: ["agents-hub", "container"] }]); // the crumb shows the project's name, the path its key
    expect(at("agents-hub", "context").level).toBe("context");
    const container = at("agents-hub", "container");
    expect(container.level).toBe("container");
    expect(ids(container)).toEqual(["container:cli", "container:db", "container:hub"]);
    const component = at("agents-hub", "component", "hub");
    expect(component.level).toBe("component");
    // the Container level is its own crumb under Context
    expect(at("agents-hub", "container").crumbs).toEqual([
      { id: "0", label: "Agents Hub", path: ["agents-hub", "container"] },
      { id: "1", label: "Containers", path: ["agents-hub", "container"] },
    ]);
    expect(component.crumbs.map((c) => c.label)).toEqual(["Agents Hub", "Containers", "hub"]);
    const module = at("agents-hub", "component", "hub", TASKS);
    expect(module.crumbs).toEqual([
      { id: "0", label: "Agents Hub", path: ["agents-hub", "container"] },
      { id: "1", label: "Containers", path: ["agents-hub", "container"] },
      { id: "2", label: "hub", path: ["agents-hub", "component", "hub"] },
      { id: "3", label: "Modules.Tasks", path: ["agents-hub", "component", "hub", TASKS] },
    ]);
    const code = at("agents-hub", "code", "hub", TASKS, `${TASKS}.TaskService`);
    expect(code.level).toBe("code");
    expect(code.crumbs.map((c) => c.label)).toEqual(["Agents Hub", "Containers", "hub", "Modules.Tasks", "TaskService"]);
    expect(code.crumbs[4]?.path).toEqual(["agents-hub", "code", "hub", TASKS, `${TASKS}.TaskService`]);
    // a key that holds "/" stays one segment of its crumb's path (never a joined text split again)
    const slashed = deriveProject(projectSet(), { ...defaultAtlasUrl("project"), path: ["a/b", "component", "src/hub", "M/N"] }, ctx);
    expect(slashed.crumbs.map((c) => c.path)).toEqual([
      ["a/b", "container"],
      ["a/b", "container"],
      ["a/b", "component", "src/hub"],
      ["a/b", "component", "src/hub", "M/N"],
    ]);
    // every level is a band input on the columns axis; totals are the view's
    for (const r of [context, container, component, module, code]) {
      expect(input(r).axis).toBe("columns");
      expect(r.canvas.totals).toEqual(cardCounts("project", projectSet()));
      expect(() => layoutBands(input(r))).not.toThrow();
    }
  });

  it("callers left, the subject in the middle, what it uses right: containers cli -> hub -> db", () => {
    const r = at("agents-hub", "container");
    expect([bandOf(r, "container:cli"), bandOf(r, "container:hub"), bandOf(r, "container:db")]).toEqual([0, 1, 2]);
  });

  it("a module at Component level is one stack line inside its folder's group, its component count at the end", () => {
    const r = at("agents-hub", "component", "hub");
    const nodes = input(r).nodes;
    expect(nodes.map((n) => [n.id, n.type, n.group])).toEqual([
      ["module:AgentsHub.Core.Indexing", "module", "folder:AgentsHub.Core"],
      ["module:AgentsHub.Modules.Graph", "module", "folder:AgentsHub.Modules"],
      ["module:AgentsHub.Modules.Memory", "module", "folder:AgentsHub.Modules"],
      [`module:${TASKS}`, "module", "folder:AgentsHub.Modules"],
    ]);
    expect(r.canvas.notes.get(`module:${TASKS}`)?.count).toBe(2);
    // the component edges added up between modules; TaskService -> TaskStore stays inside Tasks
    expect(
      input(r)
        .edges.map((e) => [e.from, e.to])
        .sort(),
    ).toEqual([
      ["module:AgentsHub.Core.Indexing", "module:AgentsHub.Modules.Graph"],
      ["module:AgentsHub.Modules.Memory", `module:${TASKS}`],
      [`module:${TASKS}`, "module:AgentsHub.Modules.Graph"],
    ]);
  });

  it("titles drop the prefix every node of the project shares; the group title keeps the full name", () => {
    const r = at("agents-hub", "component", "hub");
    expect(input(r).nodes.find((n) => n.id === `module:${TASKS}`)?.name).toBe("Modules.Tasks");
    expect(input(r).groups.find((g) => g.id === "folder:AgentsHub.Modules")?.title).toBe("AgentsHub.Modules");
  });

  it("an opened module: callers left, its components middle, what it uses right", () => {
    const r = at("agents-hub", "component", "hub", TASKS);
    expect(ids(r)).toEqual([`component:${TASKS}.TaskService`, `component:${TASKS}.TaskStore`, "component:AgentsHub.Modules.Graph.GraphService", "component:AgentsHub.Modules.Memory.FactService"].sort());
    expect(bandOf(r, "component:AgentsHub.Modules.Memory.FactService")).toBe(0);
    expect(bandOf(r, `component:${TASKS}.TaskService`)).toBe(1);
    expect(bandOf(r, `component:${TASKS}.TaskStore`)).toBe(1);
    expect(bandOf(r, "component:AgentsHub.Modules.Graph.GraphService")).toBe(2);
    expect(input(r).split).toBe(true);
    expect(input(r).widths).toBe("fit");
  });

  it("Code lays out one component as bands: CLI verbs -> RPCs -> its methods -> tables, no graph input", () => {
    const r = at("agents-hub", "code", "hub", TASKS, `${TASKS}.TaskService`);
    const i = input(r);
    expect("mode" in i).toBe(false);
    const byBand = [0, 1, 2, 3].map((b) =>
      i.nodes
        .filter((n) => i.groups.find((g) => g.id === n.group)?.band === b)
        .map((n) => n.id)
        .sort(),
    );
    expect(byBand).toEqual([["cli-verb:task add", "cli-verb:task show"], ["rpc:Tasks/Add", "rpc:Tasks/Get"], [`method:${TASKS}.TaskService#Add`, `method:${TASKS}.TaskService#Get`], ["table:ubt_Task"]]);
    expect(i.edges).toHaveLength(6);
    expect(r.canvas.byRef.get(`method:${TASKS}.TaskService#Add`)?.kind).toBe("method");
    const l = layoutBands(i);
    expect(l.counts.nodes.total).toBe(7);
    expect(r.canvas.badge).toEqual({ nodes: 7, edges: 6 });
  });

  it("a project key with two repositories shows both under one project path", () => {
    const r = at("agents-hub");
    expect(ids(r)).toEqual(["repo:C:/src/AgentsHub", "repo:C:/src/SampleApp", "system:agents-hub", "system:github"]);
    // the external system on the far side of the hub
    expect(bandOf(r, "system:github")).toBeGreaterThan(bandOf(r, "system:agents-hub") as number);
    expect(ids(deriveProject(projectSet(), { ...defaultAtlasUrl("project"), path: ["other"] }, ctx))).toEqual(["repo:C:/src/Other"]);
    expect(ids(deriveProject(projectSet(), { ...defaultAtlasUrl("project"), path: ["nobody"] }, ctx))).toEqual([]);
  });

  it("a module's commits are its components' - the days of all of them, once each, and the latest commit; a module with no row has none", () => {
    const rows: Record<string, Record<string, unknown>> = {
      "component:AgentsHub.Modules.Tasks.TaskService": { lastCommitAt: "2026-10-05T09:00:00Z", commitDays: ["2026-10-01", "2026-10-05"] },
      "component:AgentsHub.Modules.Tasks.TaskStore": { lastCommitAt: "2026-10-03T09:00:00Z", commitDays: ["2026-10-03", "2026-10-01"] },
    };
    const base = projectSet();
    const set = { ...base, nodes: base.nodes.map((n) => (rows[n.ref] ? { ...n, byOrigin: { ...n.byOrigin, [overlayOrigin]: rows[n.ref] as Record<string, unknown> } } : n)) };
    const r = deriveProject(set, { ...defaultAtlasUrl("project"), path: ["agents-hub", "component", "hub"] }, ctx);
    const module = r.canvas.byRef.get(`module:${TASKS}`) as AtlasNode;
    expect(nodeCommits(module, "2026-10-06T12:00:00Z")).toEqual({ commits: 3, daysAgo: 1, heat: 2 });
    // as of 04.10 the commit of 05.10 is not there yet
    expect(nodeCommits(module, "2026-10-04T12:00:00Z")).toEqual({ commits: 2, daysAgo: 1, heat: 2 });
    const others = ids(r).filter((id) => id !== `module:${TASKS}`);
    expect(others.length).toBeGreaterThan(0);
    for (const id of others) expect(nodeCommits(r.canvas.byRef.get(id) as AtlasNode, "2026-10-06T12:00:00Z"), id).toBeNull();
  });
});

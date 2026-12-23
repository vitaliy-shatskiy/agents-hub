// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { bandId } from "@agentshub/core/atlas/canvas";
import { kindTitle } from "@agentshub/core/atlas/landscape";
import { rawNode, row, setOf } from "@agentshub/core/atlas/testing/build";
import { dataModelSet, deploymentSet, projectSet } from "@agentshub/core/atlas/testing/sets";
import { applyWrite } from "@agentshub/core/atlas/selection";
import { defaultAtlasUrl, formatAtlasUrl, parseAtlasUrl } from "@agentshub/core/atlas/url";
import { t } from "@agentshub/core/i18n/t";
import { DataModelView } from "./DataModelView";
import { DeploymentView } from "./DeploymentView";
import { containerOfModule, drill, ProjectView } from "./ProjectView";
import { mountView } from "./mountView";

const fact = (ref: string, a: Record<string, unknown>) => rawNode(ref, { attrs: [row("parser:deploy-probe", a, "probe:pc")] });
const nodeOf = (root: HTMLElement, ref: string) => [...root.querySelectorAll<HTMLElement>("[data-node]")].find((n) => n.dataset.node === bandId(ref)) as HTMLElement;
const nodes = (root: HTMLElement) => [...root.querySelectorAll<HTMLElement>("[data-node]")];
const checked = (rows: readonly { count: number; checked: boolean }[] | undefined) => (rows ?? []).filter((r) => r.checked).reduce((n, r) => n + r.count, 0);
const drawnAndStacked = (root: HTMLElement) => nodes(root).reduce((n, el) => n + (el.dataset.count === undefined ? 1 : Number(el.dataset.count)), 0);
const footerCount = (parts: readonly { key: string; args: Record<string, unknown> }[] | null, prefix: string) => Number((parts ?? []).find((p) => p.key.startsWith(prefix))!.args.count);
const places = (root: HTMLElement) => nodes(root).map((el) => [el.dataset.node, el.style.left, el.style.top, el.style.width, el.style.height].join(" "));
const logs = "directory:C:/ProgramData/AgentsHub/logs";
const data = "directory:C:/ProgramData/AgentsHub";

describe("stacks", () => {
  const many = () =>
    setOf(
      "deployment",
      Array.from({ length: 31 }, (_, i) => rawNode(`directory:C:/d${String(i).padStart(2, "0")}`)),
    );

  it("a stack reads '+N more', never its id; a click selects it and keeps the URL's level; a linked node is drawn selected", () => {
    const v = mountView(DeploymentView, `/atlas/deployment?zoom=far&node=${encodeURIComponent("directory:C:/d29")}`, many());
    expect(nodeOf(v.container, "directory:C:/d29").getAttribute("aria-pressed")).toBe("true");
    const stack = nodes(v.container).find((n) => n.dataset.count !== undefined)!;
    expect(stack.textContent).toContain(`+${stack.dataset.count} more`);
    expect(stack.textContent).not.toContain("stack:");
    expect(stack.getAttribute("aria-label")).not.toContain("stack:");
    expect(drawnAndStacked(v.container)).toBe(31);

    fireEvent.click(stack);
    expect(v.last()).toBe(`/atlas/deployment?zoom=far&node=${stack.dataset.node}`);
    const panel = v.container.querySelector("[data-test-inspector] [data-stack-panel]")!;
    expect(panel.textContent).toContain(t("atlasMaps.stack.title", { count: Number(stack.dataset.count), group: kindTitle("directory") }));
    expect(panel.querySelectorAll("[data-stack-member]")).toHaveLength(12);
    fireEvent.keyDown(
      nodes(v.container).find((n) => n.dataset.count !== undefined)!,
      { key: "Enter" },
    );
    expect(v.last()).toBe("/atlas/deployment?zoom=middle");
  });
});

describe("deployment", () => {
  it("a mismatch shows on a fact with no access list; one chip per principal; no JSON in a tooltip", () => {
    const set = setOf("deployment", [
      fact("service:AgentsHub", { state: "mismatch", declared: "auto", observed: "manual" }),
      fact(data, { state: "mismatch", declared: { hub: "M", owner: "F" }, observed: { hub: "R", owner: "F" }, access: { hub: "R", owner: "F" } }),
    ]);
    const v = mountView(DeploymentView, "/atlas/deployment", set);
    const service = nodeOf(v.container, "service:AgentsHub");
    const chip = service.querySelector<HTMLElement>(".ah-chip--error")!;
    expect(chip.textContent).toBe("mismatch");
    expect(chip.title).toBe("mismatch: the value declared auto, observed manual");

    const dir = nodeOf(v.container, data);
    const chips = [...dir.querySelectorAll<HTMLElement>(".ah-chip--error")];
    expect(chips.map((c) => [c.textContent, c.title])).toEqual([["hub R", "mismatch: the hub account declared M, observed R"]]);
    expect(dir.textContent).toContain("owner F");
    for (const el of v.container.querySelectorAll<HTMLElement>("[title]")) expect(el.title, el.title).not.toMatch(/[{}"]/);
  });

  it("the fixture's mismatch (a plain right on a resource with an access list) is the hub account's chip", () => {
    const v = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
    const chip = nodeOf(v.container, logs).querySelector<HTMLElement>(".ah-chip--error")!;
    expect([chip.textContent, chip.title]).toEqual(["hub R", "mismatch: the hub account declared M, observed R"]);
    expect(nodeOf(v.container, data).textContent).toContain("hub M");
    expect(nodeOf(v.container, data).querySelector(".ah-chip--error")).toBeNull();
  });

  it("Declared and observed lists each fact's cells in order: name, declared, observed", () => {
    const v = mountView(DeploymentView, `/atlas/deployment?node=${encodeURIComponent(logs)}`, deploymentSet());
    const rows = [...v.container.querySelectorAll<HTMLElement>("[data-test-inspector] [data-fact]")];
    expect(rows.map((r) => [...r.querySelectorAll("dt, dd > *")].map((c) => c.textContent))).toEqual([[t("atlasProject.deploy.value"), "R", "declared M"]]);
    const split = setOf("deployment", [fact(data, { state: "mismatch", declared: { hub: "M" }, observed: { hub: "R", owner: "F" } })]);
    const w = mountView(DeploymentView, `/atlas/deployment?node=${encodeURIComponent(data)}`, split);
    expect([...w.container.querySelectorAll<HTMLElement>("[data-fact]")].map((r) => [...r.querySelectorAll("dt, dd > *")].map((c) => c.textContent))).toEqual([
      ["hub", "R", "declared M"],
      ["owner", t("atlasProject.deploy.nothingDeclares"), "F"],
    ]);
  });

  it("the state is said in the accessible name and the tooltip", () => {
    const v = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
    const says = (ref: string) => [nodeOf(v.container, ref).getAttribute("aria-label"), nodeOf(v.container, ref).title];
    for (const s of says(logs)) expect(s).toContain("mismatch: the hub account declared M, observed R");
    expect(says(data)[1]).toContain("planned: declared, not on this machine");
    expect(says(data)[0]).toContain("planned, declared, not on this machine");
    expect(says("account:NT SERVICE\\AgentsHub")[1]).toContain("observed on the live machine, in no config");
    expect(says("account:NT SERVICE\\AgentsHub")[0]).toContain("observed only, in no config");
    for (const s of says("service:AgentsHub")) expect(s).not.toMatch(/mismatch|observed only|declared, not/);
  });

  it("the frame's legend rows; chips with icon and tone, none for a zero count, a toggle drops the selection", () => {
    const v = mountView(DeploymentView, `/atlas/deployment?node=${encodeURIComponent(data)}`, deploymentSet());
    const legend = v.container.querySelector(".ah-atlas__legend")!.textContent;
    for (const key of ["legendBoth", "declaredOnly", "legendObserved", "legendMismatch", "legendAccess", "legendCheck"] as const) expect(legend, key).toContain(t(`atlasProject.deploy.${key}`));
    const chips = () => [...v.container.querySelectorAll<HTMLButtonElement>("[data-test-toolbar] button[aria-pressed]")];
    expect(chips()[0]!.classList.contains("ah-chip--error")).toBe(true);
    expect(chips().every((c) => c.querySelector(".ah-icon") !== null)).toBe(true);
    fireEvent.click(chips()[1]!);
    expect(v.last()).toBe("/atlas/deployment?only=observed-only");
    expect(chips()[1]!.classList.contains("ah-chip--info")).toBe(true);

    const none = mountView(DeploymentView, "/atlas/deployment", setOf("deployment", [fact("service:AgentsHub", { state: "both" }), fact(data, { state: "declared" })]));
    expect([...none.container.querySelectorAll("[data-test-toolbar] button[aria-pressed]")].map((c) => c.textContent)).toEqual(["Declared, not observed 1"]);
  });

  it("a node with no declared or observed value says so", () => {
    const v = mountView(DeploymentView, `/atlas/deployment?node=${encodeURIComponent("endpoint:pipe:agentshub")}`, deploymentSet());
    expect(v.container.querySelector("[data-test-inspector] [data-no-facts]")!.textContent).toBe(t("atlasProject.deploy.noFacts"));
    const some = mountView(DeploymentView, `/atlas/deployment?node=${encodeURIComponent(logs)}`, deploymentSet());
    expect(some.container.querySelector("[data-test-inspector] [data-no-facts]")).toBeNull();
  });
});

describe("project", () => {
  const pk = { projectKeys: ["agents-hub"] };
  const comp = (module: string, name: string, project: string | null) =>
    rawNode(`component:${module}.${name}`, { ...pk, label: name, attrs: [row("parser:csharp", { namespace: module, ...(project === null ? {} : { project }), methods: [] })] });
  const set = () => setOf("project", [rawNode("container:hub", { ...pk, label: "hub" }), comp("AgentsHub.Core.Indexing", "Indexer", "hub"), comp("AgentsHub.Loose", "Thing", null)]);
  const at = { ...defaultAtlasUrl("project"), path: ["agents-hub", "component"] };
  const module = (name: string) => ({ ...rawNode(`module:${name}`), kind: "module" }) as never;

  it("a module opened with no container in the path takes its components' container; none known, no drill - never an empty segment", () => {
    expect(containerOfModule(set(), "agents-hub", "AgentsHub.Core.Indexing")).toBe("hub");
    const next = applyWrite(at, drill(at, set(), "component", module("AgentsHub.Core.Indexing"))!);
    expect(next.path).toEqual(["agents-hub", "component", "hub", "AgentsHub.Core.Indexing"]);
    const text = formatAtlasUrl(next);
    expect(text).not.toContain("//");
    const [path, search = ""] = text.split("?");
    expect(parseAtlasUrl(path as string, search === "" ? "" : `?${search}`).path).toEqual(next.path);
    expect(drill(at, set(), "component", module("AgentsHub.Loose"))).toBeNull();
  });

  it("project, data model and decision kinds have their own titles", () => {
    for (const k of ["system", "container", "module", "component", "cli-verb", "rpc", "method", "table", "decision"]) expect(kindTitle(k), k).not.toBe(kindTitle("other"));
  });

  it("the Code level with nothing to draw says so; Ctrl+Backspace stays the browser's", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/code/hub", projectSet());
    expect(v.container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasProject.empty.code.title"));
    const w = mountView(ProjectView, "/atlas/project/agents-hub/container", projectSet());
    const before = w.calls.length;
    expect(fireEvent.keyDown(w.stage(), { key: "Backspace", ctrlKey: true })).toBe(true);
    expect(w.calls.length).toBe(before);
    expect(fireEvent.keyDown(w.stage(), { key: "Backspace" })).toBe(false);
    expect(w.last()).toBe("/atlas/project/agents-hub/context");
  });

  it("footer = checked rows = drawn + stacked at every level; selection moves nothing", () => {
    for (const path of ["/atlas/project/agents-hub", "/atlas/project/agents-hub/container", "/atlas/project/agents-hub/component/hub", "/atlas/project/agents-hub/code/hub/AgentsHub.Modules.Tasks/AgentsHub.Modules.Tasks.TaskService"]) {
      const v = mountView(ProjectView, path, projectSet());
      const rows = checked(v.seen.filters?.nodes);
      expect(rows, path).toBeGreaterThan(0);
      expect(footerCount(v.seen.footer as never, "atlas.footer.nodes"), path).toBe(rows);
      expect(drawnAndStacked(v.container), path).toBe(rows);
      expect(footerCount(v.seen.footer as never, "atlas.footer.edges"), path).toBe(checked(v.seen.filters?.edges));
      v.unmount();
    }
    const v = mountView(ProjectView, "/atlas/project/agents-hub/container", projectSet());
    const before = places(v.container);
    const footer = JSON.stringify(v.seen.footer);
    fireEvent.click(nodeOf(v.container, "container:hub"));
    expect(v.last()).toBe("/atlas/project/agents-hub/container?node=container:hub");
    expect(nodeOf(v.container, "container:hub").getAttribute("aria-pressed")).toBe("true");
    expect(places(v.container)).toEqual(before);
    expect(JSON.stringify(v.seen.footer)).toBe(footer);
  });
});

describe("data model", () => {
  it("the selected table is drawn selected, alone; a table is a node of the Diagram, no overlay over it", () => {
    const v = mountView(DataModelView, "/atlas/data-model/Tasks?table=table:repo@ubt_Task", dataModelSet());
    const selected = [...v.container.querySelectorAll<HTMLElement>(".ah-entity--selected")];
    expect(selected).toHaveLength(1);
    expect(selected[0]!.textContent).toContain("ubt_Task");
    expect(v.container.querySelectorAll(".ah-entity").length).toBeGreaterThan(1);
    expect(v.container.querySelector("[data-atlas-entities]")).toBeNull();
    expect(v.container.querySelectorAll(".ah-diagram > .ah-entity[data-node]").length).toBe(v.container.querySelectorAll(".ah-entity").length);
    const table = nodeOf(v.container, "table:repo@ubt_Task");
    expect(table.getAttribute("aria-label")).toContain("ubt_Task");
    expect(table.getAttribute("aria-current")).toBe("true");
    expect(table.tabIndex).toBe(0);
    expect(v.container.querySelectorAll(".ah-diagram [tabindex='0']")).toHaveLength(1);
    const before = v.calls.length;
    for (const key of ["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"]) fireEvent.keyDown(table, { key });
    expect(v.calls.length).toBeGreaterThan(before);
  });

  it("an unknown module says so; Ctrl+Backspace stays the browser's; Fit goes back to Modules", () => {
    const none = mountView(DataModelView, "/atlas/data-model/Nope", dataModelSet());
    expect(none.container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasProject.empty.module.title", { name: "Nope" }));
    const v = mountView(DataModelView, "/atlas/data-model/Tasks", dataModelSet());
    expect(v.container.querySelector(".ah-emptystate")).toBeNull();
    const before = v.calls.length;
    expect(fireEvent.keyDown(v.stage(), { key: "Backspace", ctrlKey: true })).toBe(true);
    expect(v.calls.length).toBe(before);
    fireEvent.click(v.container.querySelector(`button[aria-label="${t("diagram.zoom.fit")}"]`)!);
    expect(v.last()).toBe("/atlas/data-model");
  });

  it("the soft reference's legend key is a plain line, as it is drawn", () => {
    const v = mountView(DataModelView, "/atlas/data-model/Tasks", dataModelSet());
    const item = [...v.container.querySelectorAll<HTMLElement>(".ah-legend__item")].find((i) => i.textContent.includes(t("atlasProject.dataModel.soft")))!;
    const key = item.querySelector(".ah-legend__line")!;
    expect(key.className).toBe("ah-legend__line");
  });

  it("footer = checked rows = drawn at both levels; selection moves nothing", () => {
    for (const path of ["/atlas/data-model", "/atlas/data-model/Tasks"]) {
      const v = mountView(DataModelView, path, dataModelSet());
      const rows = checked(v.seen.filters?.nodes);
      expect(rows, path).toBeGreaterThan(0);
      expect(footerCount(v.seen.footer as never, "atlas.footer.nodes"), path).toBe(rows);
      expect(drawnAndStacked(v.container), path).toBe(rows);
      v.unmount();
    }
    const v = mountView(DataModelView, "/atlas/data-model", dataModelSet());
    const before = places(v.container);
    const footer = JSON.stringify(v.seen.footer);
    fireEvent.click(nodeOf(v.container, "table:repo@ubt_Task"));
    expect(nodeOf(v.container, "table:repo@ubt_Task").getAttribute("aria-pressed")).toBe("true");
    expect(places(v.container)).toEqual(before);
    expect(JSON.stringify(v.seen.footer)).toBe(footer);
  });
});

describe("canvas empty states", () => {
  const empty = (root: HTMLElement) => root.querySelector<HTMLElement>("[data-canvas-empty] .ah-emptystate");

  it("the filters hide every node: Nothing to draw, Clear the filters; the legend and the zoom control step aside", () => {
    const v = mountView(DataModelView, "/atlas/data-model?hide=table", dataModelSet());
    expect(empty(v.container)!.textContent).toContain(t("atlasMaps.empty.filters.title"));
    expect(empty(v.container)!.textContent).toContain(t("atlasMaps.empty.filters.body"));
    expect(v.container.querySelector<HTMLElement>(".ah-atlas__legend")!.hidden).toBe(true);
    expect(v.container.querySelector<HTMLElement>(".ah-atlas__corner")!.hidden).toBe(true);
    fireEvent.click(v.container.querySelector("[data-clear-filters]")!);
    expect(v.last()).toBe("/atlas/data-model");
    expect(empty(v.container)).toBeNull();
    expect(v.container.querySelector<HTMLElement>(".ah-atlas__legend")!.hidden).toBe(false);
  });

  it("nothing at an as-of instant: Nothing here on <instant>, Back to now; a canvas with nodes says nothing", () => {
    const none = { ...dataModelSet(), nodes: [], edges: [] };
    const v = mountView(DataModelView, "/atlas/data-model?asof=2026-10-06T03:10:00Z", (u) => (u.asOf === null ? dataModelSet() : none));
    expect(empty(v.container)!.textContent).toContain(t("atlasMaps.empty.asOf.body"));
    fireEvent.click(v.container.querySelector("[data-back-to-now]")!);
    expect(v.last()).toBe("/atlas/data-model");
    expect(empty(v.container)).toBeNull();
    expect(empty(mountView(DeploymentView, "/atlas/deployment?hide=service", deploymentSet()).container)).toBeNull();
    const bare = mountView(DataModelView, "/atlas/data-model", none);
    expect(empty(bare.container)!.textContent).toContain(t("atlasMaps.empty.none.title"));
  });

  it("a project with no containers says so and offers the landscape and the home", () => {
    const set = { ...projectSet(), nodes: projectSet().nodes.filter((n) => n.kind !== "container") };
    const v = mountView(ProjectView, "/atlas/project/agents-hub", set);
    expect(empty(v.container)!.textContent).toContain("has no containers");
    expect((v.seen.footer ?? []).map((x) => x.key)).toEqual([set.generation ? "atlas.footer.noContainers" : "atlas.footer.noContainersNoGen"]);
    expect(String((v.seen.footer ?? [])[0]?.args.name)).not.toBe("");
    fireEvent.click(v.container.querySelector("[data-open-landscape]")!);
    expect(v.last()).toBe("/atlas/landscape");
    const w = mountView(ProjectView, "/atlas/project/agents-hub", set);
    fireEvent.click(w.container.querySelector("[data-atlas-home]")!);
    expect(w.last()).toBe("/atlas");
    expect(empty(mountView(ProjectView, "/atlas/project/agents-hub", projectSet()).container)).toBeNull();
  });
});

describe("a setting that differs; where a hook is installed", () => {
  it("a mismatch of a named plain value: one chip on the node, the fact named in its tooltip and the accessible name, the inspector row as the frame", () => {
    const set = setOf("deployment", [fact("service:Indexer", { state: "mismatch", fact: "Start type", declared: "automatic", observed: "manual" })]);
    const v = mountView(DeploymentView, "/atlas/deployment?node=service:Indexer", set);
    const node = nodeOf(v.container, "service:Indexer");
    const chips = [...node.querySelectorAll<HTMLElement>(".ah-chip--error")];
    expect(chips.map((c) => [c.textContent, c.title])).toEqual([["mismatch", "mismatch: Start type declared automatic, observed manual"]]);
    expect(node.getAttribute("aria-label")).toContain("mismatch: Start type declared automatic, observed manual");
    const row = v.container.querySelector<HTMLElement>("[data-test-inspector] [data-fact]")!;
    expect([...row.querySelectorAll("dt, dd > *")].map((c) => c.textContent)).toEqual(["Start type", "manual", "declared automatic"]);
    expect(row.querySelector(".ah-chip--error")).not.toBeNull();
  });
});

describe("the project's Container level as the frame", () => {
  it("the legend says built and planned, never the kinds; a group that is no kind has no icon before its title", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/container", projectSet());
    const legend = [...v.container.querySelectorAll(".ah-atlas__legend .ah-legend__item, .ah-atlas__legend li")].map((x) => x.textContent);
    expect(v.container.querySelector(".ah-atlas__legend")!.textContent).toContain(t("atlasMaps.legend.built"));
    expect(v.container.querySelector(".ah-atlas__legend")!.textContent).toContain(t("atlasMaps.legend.planned"));
    expect(v.container.querySelector(".ah-atlas__legend")!.textContent, legend.join("|")).not.toContain(kindTitle("container"));
    const titles = [...v.container.querySelectorAll<HTMLElement>(".ah-group__title")];
    expect(titles.length).toBeGreaterThan(0);
    for (const title of titles) expect(title.querySelector(".ah-icon"), title.textContent ?? "").toBeNull();
    expect(v.container.querySelector(".ah-atlas__legend")!.textContent).not.toContain(t("atlasProject.legend.edgeNamed"));
    const comp = mountView(ProjectView, "/atlas/project/agents-hub/component/hub", projectSet());
    expect(comp.container.querySelector(".ah-atlas__legend")!.textContent).toContain(t("atlasProject.legend.edgeNamed"));
    expect(comp.container.querySelector(".ah-atlas__legend")!.textContent).toContain(t("atlasMaps.legend.changed"));
    expect(comp.container.querySelector("[data-test-toolbar] nav")!.textContent).toContain(t("atlasProject.crumb.containers"));
    expect(v.container.querySelector("[data-test-toolbar] nav")!.textContent).toContain(t("atlasProject.crumb.containers"));
  });
});

describe("a work node", () => {
  it("says Work in its tooltip and its accessible name, as its marker does to the eye; another node does not", () => {
    const set = setOf("deployment", [rawNode("directory:C:/work", { work: true }), rawNode("directory:C:/home")]);
    const v = mountView(DeploymentView, "/atlas/deployment", set);
    const work = nodeOf(v.container, "directory:C:/work");
    expect(work.title.split(t("atlasMaps.tipJoin"))).toContain(t("uiList.work"));
    expect(work.getAttribute("aria-label")).toContain(t("uiList.work"));
    expect(nodeOf(v.container, "directory:C:/home").title).not.toContain(t("uiList.work"));
  });
});

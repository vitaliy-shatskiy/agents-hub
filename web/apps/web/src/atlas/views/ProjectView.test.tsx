// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { syntheticNode } from "@agentshub/core/atlas/canvas";
import { projectSet } from "@agentshub/core/atlas/testing/sets";
import type { AtlasSet } from "@agentshub/core/atlas/views";
import { ProjectView } from "./ProjectView";
import { mountView } from "./mountView";

const component = "/atlas/project/agents-hub/code/hub/AgentsHub.Modules.Tasks/AgentsHub.Modules.Tasks.TaskService";
// The hash before a short name reads as a hex colour to the no-literals test, so the id is joined here.
const method = (name: string) => ["method:AgentsHub.Modules.Tasks.TaskService", name].join("#");
const leftOf = (root: HTMLElement, ref: string) => {
  const el = root.querySelector<HTMLElement>(`[data-node="${ref}"]`);
  expect(el, ref).not.toBeNull();
  return Number.parseFloat((el as HTMLElement).style.left);
};

describe("ProjectView", () => {
  it("1-4 change the level and the URL path (project key, container segment)", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/container?node=container:hub", projectSet());
    fireEvent.keyDown(v.stage(), { key: "3" });
    expect(v.last()).toBe("/atlas/project/agents-hub/component/hub");
    fireEvent.keyDown(v.stage(), { key: "1" });
    expect(v.last()).toBe("/atlas/project/agents-hub/context");
    fireEvent.keyDown(v.stage(), { key: "2" });
    expect(v.last()).toBe("/atlas/project/agents-hub/container");
    expect(v.calls.every((c) => c.push)).toBe(true);
    const seg = v.container.querySelector("[data-test-toolbar] [role=radiogroup]") as HTMLElement;
    expect(seg.querySelector("[aria-checked=true]")?.textContent).toBe("Container");
  });

  it("Code draws columns verbs -> RPCs -> methods -> tables", () => {
    const v = mountView(ProjectView, component, projectSet());
    const root = v.container;
    const xs = ["cli-verb:task add", "rpc:Tasks/Add", method("Add"), "table:ubt_Task"].map((r) => leftOf(root, r));
    expect([...xs].sort((a, b) => a - b)).toEqual(xs);
    expect(new Set(xs).size).toBe(4);
    expect(root.querySelector(`[data-node="${method("Get")}"]`)).not.toBeNull();
  });

  it("a project key with no node shows the EmptyState naming aghub repo add", () => {
    const v = mountView(ProjectView, "/atlas/project/nobody", projectSet());
    expect(v.container.querySelector("[data-atlas-canvas]")?.textContent).toContain("aghub repo add");
    expect(v.container.querySelector("[data-node]")).toBeNull();
  });

  it("Backspace walks up the breadcrumb", () => {
    const v = mountView(ProjectView, component, projectSet());
    const up = () => fireEvent.keyDown(v.stage(), { key: "Backspace" });
    up();
    expect(v.last()).toBe("/atlas/project/agents-hub/component/hub/AgentsHub.Modules.Tasks");
    up();
    expect(v.last()).toBe("/atlas/project/agents-hub/component/hub");
    up();
    expect(v.last()).toBe("/atlas/project/agents-hub/container");
    up();
    expect(v.last()).toBe("/atlas/project/agents-hub/context");
    const n = v.calls.length;
    up();
    expect(v.calls.length).toBe(n);
  });

  it("an opened module puts callers left and what it uses right", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/component/hub/AgentsHub.Modules.Tasks", projectSet());
    const root = v.container;
    const caller = leftOf(root, "component:AgentsHub.Modules.Memory.FactService");
    const own = leftOf(root, "component:AgentsHub.Modules.Tasks.TaskService");
    const used = leftOf(root, "component:AgentsHub.Modules.Graph.GraphService");
    expect(caller).toBeLessThan(own);
    expect(own).toBeLessThan(used);
  });

  it("Show scenario opens /atlas/dynamic/<scenario>?step=<n>", () => {
    const base = projectSet();
    const scenario = syntheticNode("scenario:add-task", "scenario", "Add a task", {
      key: "add-task",
      attrs: { name: "Add a task", actors: ["cli", "hub"], steps: [{ n: 3, from: "cli-verb:task add", to: "rpc:Tasks/Add", label: "Add", kind: "call", file: null, line: null, section: null, state: null }] },
    });
    const set: AtlasSet = { ...base, nodes: [...base.nodes, scenario] };
    const v = mountView(ProjectView, `${component}?node=rpc:Tasks/Add`, set);
    const show = v.container.querySelector("[data-test-inspector] [data-atlas-show-scenario]") as HTMLButtonElement;
    expect(show).not.toBeNull();
    fireEvent.click(show);
    expect(v.last()).toBe("/atlas/dynamic/add-task?step=1");
  });

  it("Open in Data model opens the table selected in the data model", () => {
    const v = mountView(ProjectView, `${component}?node=table:ubt_Task`, projectSet());
    const open = v.container.querySelector("[data-test-inspector] [data-atlas-open-table]") as HTMLButtonElement;
    fireEvent.click(open);
    expect(v.last()).toBe("/atlas/data-model?table=table:ubt_Task");
  });
});

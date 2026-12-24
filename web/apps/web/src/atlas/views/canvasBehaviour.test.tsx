// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { defaultAtlasUrl } from "@agentshub/core/atlas/url";
import { AtlasFrame } from "../AtlasFrame";
import { deploymentSet, projectSet } from "@agentshub/core/atlas/testing/sets";
import type { AtlasSet } from "@agentshub/core/atlas/views";
import { AtlasSidebar } from "../AtlasSidebar";
import { DeploymentView } from "./DeploymentView";
import { ProjectView } from "./ProjectView";
import { mountView } from "./mountView";
import { readAtlasHref } from "@agentshub/core/atlas/write";
import { viewUrl } from "@agentshub/core/atlas/url";
import type { AtlasCanvasProps } from "../types";

vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

/** Containers but no repository or system. */
function noContextSet(): AtlasSet {
  const s = projectSet();
  return { ...s, nodes: s.nodes.filter((n) => n.kind !== "repo" && n.kind !== "system") };
}

afterEach(() => {
  cleanup();
  localStorage.clear();
});

describe("an empty Context level explains itself", () => {
  it("a project with containers and no repository or system says so at Context and offers the Container level", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub", noContextSet());
    const empty = v.container.querySelector<HTMLElement>("[data-canvas-empty]");
    expect(empty, "a bare canvas").not.toBeNull();
    expect(empty?.textContent).toContain("agents-hub has no context to draw");
    fireEvent.click(empty?.querySelector("[data-open-container]") as HTMLElement);
    expect(v.last()).toBe("/atlas/project/agents-hub/container");
  });

  it("only external systems draw nothing at Context: it says why and what fills it", () => {
    const s = projectSet();
    const set = { ...s, nodes: s.nodes.filter((n) => n.kind !== "repo" && n.ref !== "system:agents-hub") };
    const v = mountView(ProjectView, "/atlas/project/agents-hub", set);
    const empty = v.container.querySelector<HTMLElement>("[data-canvas-empty]");
    expect(empty, "a bare canvas").not.toBeNull();
    expect(empty?.textContent).toContain("agents-hub has no context to draw");
    expect(empty?.querySelector("code[data-fill-command]")?.textContent).toBe("aghub atlas push --config <file> --write");
    expect(empty?.querySelector("code[data-fill-file]")?.textContent).toBe("tools/landscape/planned/agents-hub.json");
  });

  it("in diff mode the Context is drawn from then and now - a system only the earlier moment had is drawn, no empty state", () => {
    const url = viewUrl(readAtlasHref("/atlas/project/agents-hub?asof=2026-10-01T08:00:00Z&diff=1"));
    const noop = () => undefined;
    const props = {
      url,
      selection: null,
      set: noContextSet(),
      then: projectSet(),
      measure: (s: string) => s.length * 7,
      viewport: { width: 1920, height: 1080 },
      onUrl: vi.fn(),
      onFooter: noop,
      onToolbar: noop,
      onFilters: noop,
      onInspector: noop,
      onDrawn: noop,
    } as unknown as AtlasCanvasProps;
    const r = render(<ProjectView {...props} />);
    expect(r.container.querySelector("[data-canvas-empty]")?.textContent ?? "").not.toContain("has no context to draw");
    expect(r.container.querySelectorAll("[data-node]").length).toBeGreaterThan(0);
  });
  it("the same project at Container draws its containers", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/container", noContextSet());
    expect(v.container.querySelector("[data-canvas-empty]")).toBeNull();
    expect(v.container.querySelectorAll("[data-atlas-canvas] [data-node]").length).toBeGreaterThan(0);
  });

  it("a project with its system keeps drawing its Context", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub", projectSet());
    expect(v.container.querySelector("[data-canvas-empty]")).toBeNull();
  });
});

/** jsdom lays nothing out; the returned function restores the size. */
function sized(width: number, height: number) {
  Object.defineProperty(HTMLElement.prototype, "clientWidth", { configurable: true, get: () => width });
  Object.defineProperty(HTMLElement.prototype, "clientHeight", { configurable: true, get: () => height });
  (HTMLElement.prototype as unknown as { scrollTo: unknown }).scrollTo = () => undefined;
  return () => {
    for (const k of ["clientWidth", "clientHeight", "scrollTo"]) delete (HTMLElement.prototype as unknown as Record<string, unknown>)[k];
  };
}

describe("the minimap is off under 900 px of canvas height", () => {
  it("at 650 px no minimap, the toggle shows it and the choice is kept; at 900 px it shows", () => {
    let restore = sized(300, 650);
    try {
      const v = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
      expect(v.container.querySelector(".ah-minimap")).toBeNull();
      const toggle = v.container.querySelector("[data-minimap-toggle]") as HTMLElement;
      expect(toggle.getAttribute("aria-pressed")).toBe("false");
      fireEvent.click(toggle);
      expect(v.container.querySelector(".ah-minimap")).not.toBeNull();
      expect(localStorage.getItem("aghub.layout.v1.atlas.minimap")).toBe("true");
      v.unmount();
      localStorage.clear();
      restore();
      restore = sized(300, 900);
      const tall = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
      expect(tall.container.querySelector(".ah-minimap")).not.toBeNull();
    } finally {
      restore();
    }
  });
});

describe("F fits on every canvas", () => {
  it("Deployment: F on the canvas and off it writes the fitted level", () => {
    const v = mountView(DeploymentView, "/atlas/deployment?zoom=far", deploymentSet());
    fireEvent.keyDown(v.stage(), { key: "f" });
    // The seed fits at Near, the default level, so the address drops `zoom`.
    expect(v.last()).toBe("/atlas/deployment");
  });

  it("Project: F is no level key and still fits", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/container?zoom=far", projectSet());
    fireEvent.keyDown(document.body, { key: "F" });
    expect(v.last()).toBe("/atlas/project/agents-hub/container");
  });

  it("F off the canvas fits in a Cyrillic layout too (the key types А, the code is KeyF)", () => {
    const v = mountView(ProjectView, "/atlas/project/agents-hub/container?zoom=far", projectSet());
    fireEvent.keyDown(document.body, { key: "А", code: "KeyF", shiftKey: true });
    expect(v.last()).toBe("/atlas/project/agents-hub/container");
  });
});

describe("the dynamic view with no scenario in its path", () => {
  it("the tree selects the scenario it opens (the first by key), not the Dynamic row", () => {
    const scenarios = [
      { key: "push", label: "Push" },
      { key: "backup", label: "Backup" },
    ];
    render(<AtlasSidebar home={null} view="dynamic" path={[]} scenarios={scenarios} filters={null} onOpen={() => undefined} onToggle={() => undefined} collapsed={false} onCollapse={() => undefined} />);
    expect(screen.getByRole("treeitem", { name: /^Backup/ }).getAttribute("aria-selected")).toBe("true");
    expect(screen.getByRole("treeitem", { name: /^Dynamic/ }).getAttribute("aria-selected")).toBe("false");
  });
});
describe("the collapsed left column keeps its width", () => {
  it("collapsed with the Waiting island in it, the column is capped at its stored width", () => {
    const was = window.innerWidth;
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1400 });
    try {
      const r = render(
        <AtlasFrame
          url={defaultAtlasUrl()}
          home={null}
          set={null}
          then={null}
          loading={false}
          error={null}
          measure={null}
          viewport={{ width: 1200, height: 800 }}
          onUrl={() => undefined}
          onRefresh={() => undefined}
          regenerated={0}
          origin={window.location.origin}
          inbox={<div data-test-inbox="">a waiting card whose one line of text is very long</div>}
        />,
      );
      const left = r.container.querySelector<HTMLElement>(".ah-atlas__left") as HTMLElement;
      expect(left.querySelector("[data-test-inbox]")).not.toBeNull();
      expect(left.style.width).toBe("");
      expect(left.style.maxWidth).toMatch(/^\d+px$/);
    } finally {
      Object.defineProperty(window, "innerWidth", { configurable: true, value: was });
    }
  });
});

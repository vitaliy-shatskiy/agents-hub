// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { decisionsSet } from "@agentshub/core/atlas/testing/sets";
import { defaultAtlasUrl, viewUrl } from "@agentshub/core/atlas/url";
import type { AtlasSet } from "@agentshub/core/atlas/views";
import type { AtlasCanvasProps } from "../types";
import { DecisionsView } from "./DecisionsView";

afterEach(cleanup);

function draw(set: AtlasSet, selection: AtlasCanvasProps["selection"] = null) {
  const noop = () => undefined;
  const props: AtlasCanvasProps = {
    url: viewUrl({ ...defaultAtlasUrl("decisions"), zoom: "near" }),
    selection,
    set,
    then: null,
    measure: () => 40,
    viewport: { width: 1920, height: 1080 },
    onUrl: vi.fn(),
    onFooter: noop,
    onToolbar: noop,
    onFilters: noop,
    onInspector: noop,
    onViewport: vi.fn(),
  };
  const r = render(<DecisionsView {...props} />);
  return [...r.container.querySelectorAll<HTMLElement>("[data-label]")];
}

describe("Decisions map: one plate per trunk", () => {
  it("given the files frame and GraphTests.cs both citing into the Graph area, when drawn, then the Graph area's top carries one plate of 4 edges with the breakdown", () => {
    const s = decisionsSet();
    const set = { ...s, edges: [...s.edges, { ...s.edges[0]!, id: "6", from: "file:repo/tests/GraphTests.cs", to: "decision:repo@D1" }] };
    const plates = draw(set);
    const graph = plates.filter((p) => (p.dataset.label ?? "").endsWith("|group:area:Graph"));
    expect(graph.map((p) => p.textContent)).toEqual(["4 edges"]);
    expect(graph[0]!.getAttribute("title")).toMatch(/^4 edges on one trunk: 3 edges \(.+\), cites 1 \(GraphTests\.cs\)$/);
    expect(graph[0]!.tabIndex).toBe(0);
    expect(plates.map((p) => p.textContent).sort()).toEqual(["4 edges", "cites 1", "cites 1"]);
  });

  it("given GraphTests.cs selected, whose line the trunk plate carries, when drawn, then that plate is lit as selected, not dimmed", () => {
    const s = decisionsSet();
    const set = { ...s, edges: [...s.edges, { ...s.edges[0]!, id: "6", from: "file:repo/tests/GraphTests.cs", to: "decision:repo@D1" }] };
    const plates = draw(set, { kind: "node", ref: "file:repo/tests/GraphTests.cs", reading: false });
    const graph = plates.filter((p) => (p.dataset.label ?? "").endsWith("|group:area:Graph"));
    expect(graph.map((p) => [p.textContent, p.classList.contains("ah-edge-label--selected"), p.classList.contains("ah-edge-label--dimmed")])).toEqual([["4 edges", true, false]]);
  });

  it("given no two lines on one face, when drawn, then every line keeps its own plate with no tooltip and no tab stop", () => {
    const plates = draw(decisionsSet());
    expect(plates.map((p) => p.textContent).sort()).toEqual(["3 edges", "cites 1", "cites 1"]);
    expect(plates.filter((p) => p.hasAttribute("title") || p.tabIndex === 0)).toEqual([]);
  });
});

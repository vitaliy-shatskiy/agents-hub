// @vitest-environment jsdom
import { render } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { layoutGraph } from "@agentshub/core/layout/layout";
import { nearestInDirection } from "@agentshub/core/layout/nav";
import { selectLayout } from "@agentshub/core/layout/select";
import { FOCUS, base, edge, node, pathOf, piled401, plateStub, withDegrees } from "@agentshub/core/layout/testing/graphs";
import type { GraphLayout, GraphLayoutInput, Id, SelectedLayout } from "@agentshub/core/layout/types";
import { Icon } from "../ui";
import { Diagram } from "./Diagram";
import type { NodeFace } from "./Diagram";

function small(extra = false): GraphLayoutInput {
  const nodes = [node(FOCUS, 0), node("r:1", 1, { name: "right" }), node("l:1", -1, { name: "left" })];
  const edges = [edge("e:r", FOCUS, "r:1", { type: "blocks" }), edge("e:l", "l:1", FOCUS, { type: "cites", origin: "user" })];
  if (extra) {
    nodes.push(node("r:2", 1, { name: "right two" }));
    edges.push(edge("e:x", "r:1", "r:2", { type: "links" }));
  }
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

const facesOf = (l: GraphLayout): Map<Id, NodeFace> => new Map(l.nodes.map((n): [Id, NodeFace] => [n.id, { title: `T ${n.id}`, subtitle: `S ${n.id}`, icon: "task", family: 1, tooltip: `tip ${n.id}` }]));

function setup(input: GraphLayoutInput = small(), selected: Id | null = null, opts: { path?: 0 | 1 | 2; tweak?: (faces: Map<Id, NodeFace>) => void } = {}) {
  const layout = layoutGraph(input);
  const view: SelectedLayout = selectLayout(layout, { selected, path: opts.path }, plateStub);
  const onSelect = vi.fn();
  const onOpen = vi.fn();
  const faces = facesOf(layout);
  for (const g of layout.groups) faces.set(g.id, { title: `Group ${g.type}`, subtitle: "", icon: "task", family: 1, tooltip: "" });
  opts.tweak?.(faces);
  const utils = render(<Diagram label="Graph" layout={layout} view={view} faces={faces} focusId={input.focus} selectedId={selected} onSelect={onSelect} onOpen={onOpen} />);
  const root = utils.container.querySelector(".ah-diagram") as HTMLElement;
  const el = (id: Id) => root.querySelector<HTMLElement>(`[data-node="${CSS.escape(id)}"]`)!;
  return { ...utils, layout, view, root, el, onSelect, onOpen };
}

/** A line's id is made by the engine. */
const lineOf = (view: SelectedLayout, edgeId: Id): Id => view.lines.find((l) => l.ids.includes(edgeId))!.id;

const tabStops = (root: HTMLElement) => [...root.querySelectorAll<HTMLElement>("[data-node]")].filter((n) => n.tabIndex === 0).map((n) => n.dataset.node);

describe("Diagram", () => {
  it("is one group named by its label, as large as the layout, never scaled", () => {
    const { root, layout } = setup();
    expect(root.getAttribute("role")).toBe("group");
    expect(root.getAttribute("aria-label")).toBe("Graph");
    expect(root.style.width).toBe(`${layout.width}px`);
    expect(root.style.height).toBe(`${layout.height}px`);
    expect(root.outerHTML).not.toMatch(/transform|zoom|scale/);
  });

  it("places every node at its box in whole pixels, by left/top/width/height and no transform", () => {
    const { layout, el } = setup();
    expect(layout.nodes.length).toBe(3);
    for (const n of layout.nodes) {
      const e = el(n.id);
      expect([e.style.left, e.style.top, e.style.width, e.style.height]).toEqual([`${n.box.x}px`, `${n.box.y}px`, `${n.box.w}px`, `${n.box.h}px`]);
      expect(e.style.transform).toBe("");
      expect(e.className).toContain("ah-node--abs");
    }
  });

  it("draws a line as M x+0.5 y+0.5 L ... from its points, with data-edge", () => {
    const { view, root } = setup();
    expect(view.lines.length).toBe(2);
    for (const line of view.lines) {
      const path = root.querySelector(`path.ah-edge[data-edge="${line.id}"]`)!;
      const expected = line.points.map(([x, y], i) => `${i ? "L" : "M"}${x + 0.5} ${y + 0.5}`).join(" ");
      expect(path.getAttribute("d")).toBe(expected);
      expect(path.getAttribute("d")).toMatch(/^M\d+\.5 \d+\.5 L\d+\.5 \d+\.5/);
    }
  });

  it("puts a head, a polygon.ah-edge-head, at each end a line points to", () => {
    const { view, root } = setup();
    for (const line of view.lines) {
      const heads = root.querySelectorAll(`polygon.ah-edge-head[data-edge-head="${line.id}"]`);
      expect(heads.length).toBe(Number(line.headA) + Number(line.headB));
      expect(heads.length).toBeGreaterThan(0);
    }
  });

  it("a head's tip sits on its end point and its base lies behind it on the run into the node", () => {
    const { view, root } = setup();
    const line = view.lines.find((l) => l.ids.includes("e:r"))!;
    expect(line.headB).toBe(true);
    const poly = root.querySelector(`polygon.ah-edge-head[data-edge-head="${line.id}"]`)!;
    const pts = poly
      .getAttribute("points")!
      .split(" ")
      .map((p) => p.split(",").map(Number) as [number, number]);
    const end = line.points[line.points.length - 1]!;
    const prev = line.points[line.points.length - 2]!;
    expect(pts[0]).toEqual([end[0] + 0.5, end[1] + 0.5]);
    expect(end[1]).toBe(prev[1]);
    expect(pts[1]![0]).toBeLessThan(pts[0]![0]);
    expect(pts[2]![0]).toBe(pts[1]![0]);
  });

  it("classes a line by its tone and its plan: selected, strong, dimmed, planned", () => {
    const input = small(true);
    const planned = { ...input, edges: input.edges.map((e) => (e.id === "e:x" ? { ...e, planned: true } : e)) };
    const { root, view } = setup(planned, "l:1");
    const path = (edgeId: Id) => root.querySelector(`path[data-edge="${lineOf(view, edgeId)}"]`)!.getAttribute("class")!;
    expect(path("e:l")).toContain("ah-edge--selected");
    expect(path("e:r")).toBe("ah-edge");
    expect(path("e:x")).toContain("ah-edge--planned");
    expect(path("e:x")).toContain("ah-edge--dimmed");
  });

  it("paints the edge layer, then groups, then labels, then nodes (EdgeLabel README)", () => {
    const { root, layout, view } = setup(piled401({ open: 1 }), "q:001");
    expect(layout.groups.length).toBe(1);
    expect(view.labels.length).toBeGreaterThan(0);
    const rank = { svg: 0, group: 1, label: 2, node: 3 };
    const kinds = [...root.children].map((c) => (c.matches(".ah-group") ? "group" : c.matches("svg") ? "svg" : c.matches(".ah-edge-label") ? "label" : c.matches(".ah-node") ? "node" : "other"));
    expect(kinds).not.toContain("other");
    expect(new Set(kinds)).toEqual(new Set(["group", "svg", "label", "node"]));
    const ranks = kinds.map((k) => rank[k as keyof typeof rank]);
    expect(ranks).toEqual([...ranks].sort((a, b) => a - b));
  });

  it("titles a group from its face on the plate the engine placed", () => {
    const { root, layout } = setup(piled401({ open: 1 }));
    const g = layout.groups[0]!;
    const el = root.querySelector<HTMLElement>(`.ah-group[data-group="${CSS.escape(g.id)}"]`)!;
    expect(el.getAttribute("role")).toBe("group");
    expect(el.getAttribute("aria-label")).toBe(`Group ${g.type}`);
    expect([el.style.left, el.style.top, el.style.width, el.style.height]).toEqual([`${g.box.x}px`, `${g.box.y}px`, `${g.box.w}px`, `${g.box.h}px`]);
    const title = el.querySelector<HTMLElement>(".ah-group__title")!;
    expect(title.textContent).toBe(`Group ${g.type}${g.count}`);
    expect(title.style.left).toBe(`${g.titleBox.x - g.box.x - 1}px`);
    expect(title.style.top).toBe(`${g.titleBox.y - g.box.y - 1}px`);
  });

  it("marks the selected node with aria-pressed and ah-node--selected", () => {
    const { el } = setup(small(), "r:1");
    expect(el("r:1").getAttribute("aria-pressed")).toBe("true");
    expect(el("r:1").className).toContain("ah-node--selected");
    expect(el("l:1").getAttribute("aria-pressed")).toBe("false");
  });

  it("marks the focus ah-node--current with its outline and no inline locate icon; the selection is a different mark", () => {
    const { el } = setup(small(), "r:1");
    const locate = render(<Icon name="locate" />).container.innerHTML;
    expect(el(FOCUS).className).toContain("ah-node--current");
    expect(el(FOCUS).innerHTML).not.toContain(locate);
    expect(el("r:1").className).not.toContain("ah-node--current");
    expect(el("r:1").innerHTML).not.toContain(locate);
    expect(el(FOCUS).getAttribute("aria-label")).toContain("current");
  });

  it("draws a pile and a stack as ah-node--stack with data-count; a plain node has neither", () => {
    const { layout, el } = setup(piled401());
    const piles = layout.nodes.filter((n) => n.kind === "pile");
    expect(piles.length).toBe(8);
    for (const p of piles) {
      expect(el(p.id).className).toContain("ah-node--stack");
      expect(el(p.id).getAttribute("data-count")).toBe(String(p.count));
    }
    expect(el(FOCUS).className).not.toContain("ah-node--stack");
    expect(el(FOCUS).hasAttribute("data-count")).toBe(false);
  });

  it("reads a node's words from its face: title, subtitle, tooltip, planned in the name", () => {
    const layout = layoutGraph(small());
    const faces = facesOf(layout);
    faces.set("r:1", { title: "Right", subtitle: "task DEMO-1", icon: "task", family: 3, tooltip: "A tip", planned: true, code: true });
    const view = selectLayout(layout, { selected: null }, plateStub);
    const { container } = render(<Diagram label="G" layout={layout} view={view} faces={faces} focusId={FOCUS} selectedId={null} onSelect={vi.fn()} onOpen={vi.fn()} />);
    const e = container.querySelector<HTMLElement>('[data-node="r:1"]')!;
    expect(e.querySelector(".ah-node__title")!.textContent).toBe("Right");
    expect(e.querySelector(".ah-node__sub")!.textContent).toBe("task DEMO-1");
    expect(e.getAttribute("title")).toBe("A tip");
    expect(e.className).toContain("ah-node--planned");
    expect(e.className).toContain("ah-node--code");
    expect(e.querySelector(".ah-swatch")!.className).toContain("ah-viz-3");
    expect(e.getAttribute("aria-label")).toBe("Right, task DEMO-1, planned");
  });

  it("hover never selects", async () => {
    const { el, onSelect, onOpen } = setup();
    await userEvent.hover(el("r:1"));
    await userEvent.unhover(el("r:1"));
    expect(onSelect).not.toHaveBeenCalled();
    expect(onOpen).not.toHaveBeenCalled();
  });

  it("the first click selects, a click on the selected node opens it", async () => {
    const first = setup();
    await userEvent.click(first.el("r:1"));
    expect(first.onSelect).toHaveBeenCalledExactlyOnceWith("r:1");
    expect(first.onOpen).not.toHaveBeenCalled();
    first.unmount();
    const second = setup(small(), "r:1");
    await userEvent.click(second.el("r:1"));
    expect(second.onOpen).toHaveBeenCalledExactlyOnceWith("r:1");
    expect(second.onSelect).not.toHaveBeenCalled();
  });

  it("is one tab stop: the selected node, else the focus", () => {
    const a = setup(small(), "l:1");
    expect(tabStops(a.root)).toEqual(["l:1"]);
    a.unmount();
    const b = setup();
    expect(tabStops(b.root)).toEqual([FOCUS]);
  });

  it("an arrow selects nearestInDirection and moves keyboard focus there", async () => {
    const { el, layout, onSelect } = setup(small(), FOCUS);
    el(FOCUS).focus();
    const right = nearestInDirection(layout, FOCUS, "right");
    expect(right).toBe("r:1");
    await userEvent.keyboard("{ArrowRight}");
    expect(onSelect).toHaveBeenLastCalledWith(right);
    expect(document.activeElement).toBe(el("r:1"));
    el(FOCUS).focus();
    await userEvent.keyboard("{ArrowLeft}");
    expect(onSelect).toHaveBeenLastCalledWith("l:1");
  });

  it("an arrow with nothing beyond leaves the selection alone", async () => {
    const { el, onSelect } = setup(small(), "r:1");
    el("r:1").focus();
    await userEvent.keyboard("{ArrowRight}");
    expect(onSelect).not.toHaveBeenCalled();
  });

  it("Enter opens the node it is on, without selecting it first; Esc clears the selection", async () => {
    const { el, onSelect, onOpen } = setup(small(), FOCUS);
    el("r:1").focus();
    await userEvent.keyboard("{Enter}");
    expect(onOpen).toHaveBeenCalledExactlyOnceWith("r:1");
    expect(onSelect).not.toHaveBeenCalled();
    await userEvent.keyboard("{Escape}");
    expect(onSelect).toHaveBeenCalledExactlyOnceWith(null);
  });

  it("a label prints PlacedLabel.text in a plate of its box, with the icon of an origin that is not a file", () => {
    const { root, view } = setup();
    expect(view.labels.map((l) => l.line).sort()).toEqual([lineOf(view, "e:l"), lineOf(view, "e:r")].sort());
    for (const label of view.labels) {
      const el = root.querySelector<HTMLElement>(`.ah-edge-label[data-label="${label.line}"]`)!;
      expect(el.textContent).toBe(label.text);
      expect([el.style.left, el.style.top, el.style.width, el.style.height]).toEqual([`${label.box.x}px`, `${label.box.y}px`, `${label.box.w}px`, `${label.box.h}px`]);
      expect(el.style.whiteSpace).toBe("nowrap");
      expect(el.querySelectorAll("svg").length).toBe(label.icon === "file" ? 0 : 1);
    }
    expect(view.labels.find((l) => l.line === lineOf(view, "e:l"))!.icon).toBe("user");
    const user = render(<Icon name="user" size={12} />).container.innerHTML;
    expect(root.querySelector(`[data-label="${lineOf(view, "e:l")}"]`)!.innerHTML).toContain(user);
  });

  it("tones a label like its line: the selected one reads in the text colour, a strong one in the plate's own", () => {
    const { root, view } = setup(small(), "r:1");
    expect(root.querySelector(`[data-label="${lineOf(view, "e:r")}"]`)!.className).toContain("ah-edge-label--selected");
    expect(root.querySelector(`[data-label="${lineOf(view, "e:l")}"]`)!.className).toBe("ah-edge-label ah-edge-label--abs");
  });

  it("draws the commit origin's icon on a label, and none for a file", () => {
    const input = small();
    const withCommit = { ...input, edges: input.edges.map((e) => (e.id === "e:r" ? { ...e, origin: "commit" as const } : e.id === "e:l" ? { ...e, origin: "file" as const } : e)) };
    const { root, view } = setup(withCommit);
    const commit = render(<Icon name="commit" size={12} />).container.innerHTML;
    expect(root.querySelector(`[data-label="${lineOf(view, "e:r")}"]`)!.innerHTML).toContain(commit);
    expect(root.querySelector(`[data-label="${lineOf(view, "e:l")}"]`)!.querySelectorAll("svg").length).toBe(0);
  });

  it("tones a dimmed label: a Path-mode line that is not the chosen path reads dimmed", () => {
    const { root, view } = setup(pathOf([2, 3]), null, { path: 0 });
    const dimmed = view.labels.filter((l) => view.lines.find((x) => x.id === l.line)!.tone === "dimmed");
    expect(dimmed.length).toBeGreaterThan(0);
    for (const l of dimmed) expect(root.querySelector(`[data-label="${l.line}"]`)!.className).toContain("ah-edge-label--dimmed");
  });

  it("dims the nodes the selection leaves out, from the layout, and keeps the selected one and its neighbours lit", () => {
    const { el } = setup(small(true), "l:1");
    expect(el("l:1").className).not.toContain("ah-node--dimmed");
    expect(el(FOCUS).className).not.toContain("ah-node--dimmed");
    expect(el("r:1").className).toContain("ah-node--dimmed");
    expect(el("r:2").className).toContain("ah-node--dimmed");
  });

  it("dims nothing while nothing is selected and no line is dimmed", () => {
    const { root } = setup();
    expect(root.querySelectorAll(".ah-node--dimmed").length).toBe(0);
  });

  it("Path mode dims the nodes of the paths not chosen, never the ends", () => {
    const { el, root } = setup(pathOf([2, 3]), null, { path: 0 });
    expect(root.querySelectorAll(".ah-node--dimmed").length).toBeGreaterThan(0);
    expect(el("p:from").className).not.toContain("ah-node--dimmed");
    expect(el("p:to").className).not.toContain("ah-node--dimmed");
  });

  it("face.dimmed overrides the derived dimming either way", () => {
    const { el } = setup(small(true), "l:1", {
      tweak: (faces) => {
        faces.set("r:1", { ...faces.get("r:1")!, dimmed: false });
        faces.set("l:1", { ...faces.get("l:1")!, dimmed: true });
      },
    });
    expect(el("r:1").className).not.toContain("ah-node--dimmed");
    expect(el("l:1").className).toContain("ah-node--dimmed");
  });

  it("dims a group when the selection leaves all its members out, and not when it holds the selected one", () => {
    const input = piled401({ open: 1 });
    const probe = layoutGraph(input);
    const g = probe.groups[0]!;
    const member = probe.nodes.find((n) => n.group === g.id && n.kind === "node")!.id;
    const otherPile = probe.nodes.find((n) => n.kind === "pile")!.id;
    const group = (root: HTMLElement) => root.querySelector(`.ah-group[data-group="${CSS.escape(g.id)}"]`)!;
    const none = setup(input);
    expect(group(none.root).className).not.toContain("ah-group--dimmed");
    none.unmount();
    const away = setup(input, otherPile);
    expect(group(away.root).className).toContain("ah-group--dimmed");
    away.unmount();
    const inside = setup(input, member);
    expect(group(inside.root).className).not.toContain("ah-group--dimmed");
  });

  it("draws the engine's planned flag dashed and names it, with no planned face", () => {
    const input = small();
    const planned = { ...input, nodes: input.nodes.map((n) => (n.id === "r:1" ? { ...n, planned: true } : n)) };
    const { el } = setup(planned);
    expect(el("r:1").className).toContain("ah-node--planned");
    expect(el("r:1").getAttribute("aria-label")).toContain("planned");
    expect(el("l:1").className).not.toContain("ah-node--planned");
  });

  it("a work node carries the Work chip with its word and says Work in its name", () => {
    const { el } = setup(small(), null, { tweak: (faces) => faces.set("r:1", { ...faces.get("r:1")!, work: true }) });
    const chip = el("r:1").querySelector(".ah-work")!;
    expect(chip.textContent).toBe("Work");
    expect(el("r:1").getAttribute("aria-label")).toBe("T r:1, S r:1, Work");
    expect(el("r:1").hasAttribute("data-work")).toBe(true);
    expect(el("l:1").querySelector(".ah-work")).toBeNull();
  });

  it("clip middle keeps the last 10 characters of a long title whole and cuts in the middle", () => {
    const { el } = setup(small(), null, { tweak: (faces) => faces.set("r:1", { ...faces.get("r:1")!, title: "reference_sanitised_hooks.md", clip: "middle" }) });
    const title = el("r:1").querySelector(".ah-node__title")!;
    expect(title.className).toContain("ah-node__title--mid");
    expect([...title.children].map((c) => c.textContent)).toEqual(["reference_sanitise", "d_hooks.md"]);
  });

  it("clip middle keeps a path's whole file name (up to 24 characters) as the tail; a longer one keeps its last 10", () => {
    const tail = (title: string) => {
      const { el, unmount } = setup(small(), null, { tweak: (faces) => faces.set("r:1", { ...faces.get("r:1")!, title, clip: "middle" }) });
      const parts = [...el("r:1").querySelector(".ah-node__title")!.children].map((c) => c.textContent);
      unmount();
      return parts;
    };
    expect(tail("DemoSandbox/CLAUDE.local.md")).toEqual(["DemoSandbox/", "CLAUDE.local.md"]);
    expect(tail("C:/Users/x/DemoSandbox/CLAUDE.md")).toEqual(["C:/Users/x/DemoSandbox/", "CLAUDE.md"]);
    expect(tail("docs/a_file_name_well_over_24_chars.md")).toEqual(["docs/a_file_name_well_over_2", "4_chars.md"]);
  });

  it("clip middle leaves a short title and the default clip alone", () => {
    const { el } = setup(small(), null, { tweak: (faces) => faces.set("r:1", { ...faces.get("r:1")!, title: "short.md", clip: "middle" }) });
    expect(el("r:1").querySelector(".ah-node__title")!.className).not.toContain("--mid");
    expect(el("l:1").querySelector(".ah-node__title")!.className).not.toContain("--mid");
  });

  it("arrowheads carry data-edge-head, so [data-edge] selects lines only", () => {
    const { root, view } = setup();
    expect(root.querySelectorAll("[data-edge]").length).toBe(view.lines.length);
    expect(root.querySelectorAll("polygon[data-edge]").length).toBe(0);
    expect(root.querySelectorAll("polygon[data-edge-head]").length).toBeGreaterThan(0);
  });
});

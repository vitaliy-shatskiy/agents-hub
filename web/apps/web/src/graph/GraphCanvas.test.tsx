// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useRef } from "react";
import { flushSync } from "react-dom";
import { createRoot } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { GraphLayout, SelectedLayout } from "@agentshub/core/layout/types";
import { GraphCanvas, useCentredFocus, type GraphCanvasProps } from "./GraphCanvas";

const layout = { nodes: [{ id: "task:F", current: true, box: { x: 1000, y: 400, w: 200, h: 52 } }], groups: [], width: 3000, height: 1200 } as unknown as GraphLayout;

/** jsdom lays nothing out: the test sets the size. */
function sized(el: HTMLDivElement, size: { width: number; height: number }) {
  Object.defineProperty(el, "clientWidth", { configurable: true, get: () => size.width });
  Object.defineProperty(el, "clientHeight", { configurable: true, get: () => size.height });
}

function setup(size: { width: number; height: number }) {
  let el: HTMLDivElement | null = null;
  function Probe({ offsetX }: { offsetX: number }) {
    const ref = useRef<HTMLDivElement | null>(null);
    useCentredFocus(ref, layout, offsetX);
    return (
      <div
        ref={(node) => {
          if (node && node !== el) sized(node, size);
          el = node;
          ref.current = node;
        }}
      />
    );
  }
  const r = render(<Probe offsetX={0} />);
  return { el: () => el as unknown as HTMLDivElement, again: (offsetX: number) => r.rerender(<Probe offsetX={offsetX} />) };
}

describe("GraphCanvas: the legend is the toolbar's; the minimap toggle", () => {
  const props = (onViewport: (v: { width: number; height: number }) => void): GraphCanvasProps => ({
    label: "canvas",
    layout: { nodes: [], groups: [], lines: [], jumps: [], width: 400, height: 300 } as unknown as GraphLayout,
    view: { lines: [], labels: [], dropped: 0 } as unknown as SelectedLayout,
    faces: new Map(),
    focusId: null,
    selectedId: null,
    onSelect: () => {},
    onOpen: () => {},
    level: "near",
    onLevel: () => {},
    onFit: () => {},
    changed: 0,
    onRefresh: () => {},
    onViewport,
  });
  const canvas = { height: 600 };
  const box = (el: HTMLElement, prop: "offsetLeft" | "offsetWidth" | "clientWidth" | "clientHeight") => (el.hasAttribute("data-graph-canvas") ? { offsetLeft: 0, offsetWidth: 1000, clientWidth: 1000, clientHeight: canvas.height }[prop] : 0);
  const props$ = ["offsetLeft", "offsetWidth", "clientWidth", "clientHeight"] as const;
  const saved = props$.map((k) => [k, Object.getOwnPropertyDescriptor(HTMLElement.prototype, k) ?? Object.getOwnPropertyDescriptor(Element.prototype, k)] as const);
  beforeEach(() => {
    localStorage.clear();
    canvas.height = 600;
    for (const k of props$)
      Object.defineProperty(HTMLElement.prototype, k, {
        configurable: true,
        get(this: HTMLElement) {
          return box(this, k);
        },
      });
  });
  afterEach(() => {
    cleanup();
    for (const [k, d] of saved)
      if (d) Object.defineProperty(HTMLElement.prototype, k, d);
      else delete (HTMLElement.prototype as unknown as Record<string, unknown>)[k];
  });

  it("the layout is given the whole canvas; nothing of the legend stands on it", () => {
    const seen: { width: number; height: number }[] = [];
    const { container } = render(<GraphCanvas {...props((v) => seen.push(v))} />);
    expect(seen.at(-1)).toEqual({ width: 1000, height: 600 });
    expect(container.querySelector(".ah-graph__legend")).toBeNull();
  });

  it("under 900 px of canvas the minimap starts off; the toggle turns it on and the choice is kept per browser", () => {
    render(<GraphCanvas {...props(() => {})} />);
    const toggle = () => document.querySelector<HTMLElement>("[data-minimap-toggle]")!;
    expect(toggle().getAttribute("aria-pressed")).toBe("false");
    expect(toggle().getAttribute("aria-label")).toBe("Show the minimap");
    fireEvent.click(toggle());
    expect(toggle().getAttribute("aria-pressed")).toBe("true");
    expect(localStorage.getItem("aghub.layout.v1.graph.minimap")).toBe("true");
  });

  it("at 900 px of canvas or more the minimap starts on; a stored choice wins", () => {
    canvas.height = 900;
    const first = render(<GraphCanvas {...props(() => {})} />);
    expect(document.querySelector("[data-minimap-toggle]")!.getAttribute("aria-pressed")).toBe("true");
    first.unmount();
    localStorage.setItem("aghub.layout.v1.graph.minimap", "false");
    render(<GraphCanvas {...props(() => {})} />);
    expect(document.querySelector("[data-minimap-toggle]")!.getAttribute("aria-pressed")).toBe("false");
  });

  it("given 900 px of canvas, when the first frame commits (no passive effect run yet), then the toggle already says on", () => {
    // A root outside act, so React runs passive effects after the paint, as a browser does.
    canvas.height = 900;
    const host = document.createElement("div");
    document.body.append(host);
    const g = globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean };
    const was = g.IS_REACT_ACT_ENVIRONMENT;
    g.IS_REACT_ACT_ENVIRONMENT = false;
    const root = createRoot(host);
    try {
      flushSync(() => root.render(<GraphCanvas {...props(() => {})} />));
      expect(host.querySelector("[data-minimap-toggle]")?.getAttribute("aria-pressed")).toBe("true");
    } finally {
      root.unmount();
      host.remove();
      g.IS_REACT_ACT_ENVIRONMENT = was;
    }
  });

  it("given a canvas with no size yet (not laid out), the toggle keeps the old default (off) and nothing throws", () => {
    canvas.height = 0;
    render(<GraphCanvas {...props(() => {})} />);
    expect(document.querySelector("[data-minimap-toggle]")!.getAttribute("aria-pressed")).toBe("false");
  });

  it("given a line whose end lies right of the canvas, a border marker points at it; scrolled there, it leaves and the other end gets one", () => {
    // A in view at the left, B 2500 px in, beyond the 1000 px canvas; one line between them.
    const box = (x: number) => ({ x, y: 100, w: 200, h: 52 });
    const line = { id: "l", ids: ["e"], a: "task:A", b: "task:B", type: "blocks", kind: "bracket", points: [], headA: false, headB: true, towardFocus: true, planned: false, origin: "file", capped: false, zone: null, tone: "strong" };
    const wide = {
      ...props(() => {}),
      layout: {
        nodes: [
          { id: "task:A", kind: "node", column: 0, box: box(100) },
          { id: "task:B", kind: "node", column: 1, box: box(2500) },
        ],
        groups: [],
        lines: [line],
        jumps: [],
        width: 3000,
        height: 600,
      } as unknown as GraphLayout,
      view: { lines: [line], labels: [], dropped: 0 } as unknown as SelectedLayout,
    };
    const { container } = render(<GraphCanvas {...wide} />);
    const markers = () => screen.queryAllByRole("button", { name: /out of view/ }).map((m) => [m.getAttribute("aria-label"), m.style.left, m.style.top]);
    // 32 gutter + 1000 content + 4; vertically B's middle (32 + 126) less half the marker.
    expect(markers()).toEqual([["task:B is out of view: scroll to it", "1036px", "146px"]]);
    const el = container.querySelector<HTMLElement>("[data-graph-canvas]")!;
    el.scrollLeft = 2000;
    fireEvent.scroll(el);
    expect(markers()).toEqual([["task:A is out of view: scroll to it", "4px", "146px"]]);
    fireEvent.click(screen.getByRole("button", { name: /out of view/ }));
    expect(el.scrollLeft).toBe(0);
  });

  const around = (ends: Record<string, { x: number; y: number }>) => {
    const node = (id: string, x: number, y: number) => ({ id, kind: "node", column: 0, box: { x, y, w: 200, h: 52 } });
    const lines = Object.keys(ends).map((id) => ({
      id: `V|${id}`,
      ids: ["e"],
      a: "task:V",
      b: id,
      type: "blocks",
      kind: "bracket",
      points: [],
      headA: false,
      headB: true,
      towardFocus: true,
      planned: false,
      origin: "file",
      capped: false,
      zone: null,
      tone: "strong",
    }));
    return {
      ...props(() => {}),
      layout: { nodes: [node("task:V", 1100, 1100), ...Object.entries(ends).map(([id, p]) => node(id, p.x, p.y))], groups: [], lines, jumps: [], width: 3000, height: 3000 } as unknown as GraphLayout,
      view: { lines, labels: [], dropped: 0 } as unknown as SelectedLayout,
    };
  };
  const scrolledTo = (p: GraphCanvasProps, x: number, y: number) => {
    const { container } = render(<GraphCanvas {...p} />);
    const el = container.querySelector<HTMLElement>("[data-graph-canvas]")!;
    el.scrollLeft = x;
    el.scrollTop = y;
    fireEvent.scroll(el);
    return el;
  };
  const rect = (m: HTMLElement) => ({ x: parseFloat(m.style.left), y: parseFloat(m.style.top), w: 24, h: 24 });
  const overlap = (p: ReturnType<typeof rect>, q: ReturnType<typeof rect>) => p.x < q.x + q.w && q.x < p.x + p.w && p.y < q.y + q.h && q.y < p.y + p.h;

  it("markers sit in a gutter outside the content, so they never cover a node at the canvas's edge", () => {
    const el = scrolledTo(around({ "task:R": { x: 2500, y: 1100 } }), 1000, 1000);
    // 32 + 1000: beyond the content's right edge.
    expect(el.style.inset).toBe("32px");
    const [m] = screen.getAllByRole("button", { name: /out of view/ });
    expect(rect(m!).x).toBeGreaterThanOrEqual(32 + 1000);
  });

  it("given one end beyond the top-left corner on the left and one on the top, then two markers whose boxes do not overlap, each scrolling to its own end", () => {
    // L and T both clamp to the same corner.
    const el = scrolledTo(around({ "task:L": { x: 100, y: 900 }, "task:T": { x: 900, y: 100 } }), 1000, 1000);
    const left = screen.getByRole("button", { name: "task:L is out of view: scroll to it" });
    const top = screen.getByRole("button", { name: "task:T is out of view: scroll to it" });
    expect(overlap(rect(left), rect(top))).toBe(false);
    fireEvent.click(top);
    expect([el.scrollLeft, el.scrollTop]).toEqual([500, 0]);
  });

  it("given a canvas 10 px high, the marker sits at its middle inside the stage, not past its bottom", () => {
    canvas.height = 10;
    scrolledTo(around({ "task:R": { x: 2500, y: 1100 } }), 1000, 1110);
    const [m] = screen.getAllByRole("button", { name: /out of view/ });
    expect(m!.style.top).toBe("25px");
  });

  it("a picture narrower than the canvas sits in its middle, not at its left edge", () => {
    const { container } = render(<GraphCanvas {...props(() => {})} />);
    const inner = container.querySelector<HTMLElement>("[data-graph-canvas] > div")!;
    expect(inner.style.paddingLeft).toBe("300px");
  });

  it("a tall picture's minimap stays at most 160 px high", () => {
    canvas.height = 900;
    const tall = { ...props(() => {}), layout: { nodes: [], groups: [], lines: [], jumps: [], width: 600, height: 3000 } as unknown as GraphLayout };
    render(<GraphCanvas {...tall} />);
    const svg = document.querySelector<SVGElement>("svg[viewBox]")!;
    expect(Number(svg.getAttribute("height"))).toBeLessThanOrEqual(160);
    expect(Number(svg.getAttribute("width"))).toBeLessThanOrEqual(160);
  });
});
describe("useCentredFocus", () => {
  it("centres the focus, and again when the canvas changes size with the focus box where it was", () => {
    const size = { width: 800, height: 600 };
    const s = setup(size);
    expect([s.el().scrollLeft, s.el().scrollTop]).toEqual([700, 126]);
    size.width = 400;
    s.again(0);
    expect(s.el().scrollLeft).toBe(900);
  });

  it("a legend that moves the diagram after the reader scrolled shifts the view with it, never re-centres", () => {
    const size = { width: 800, height: 600 };
    const s = setup(size);
    s.el().scrollLeft = 50;
    s.again(181);
    expect(s.el().scrollLeft).toBe(231);
  });
});

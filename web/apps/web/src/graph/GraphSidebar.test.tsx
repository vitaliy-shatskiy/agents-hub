// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/react";
import { useState } from "react";
import { beforeEach, describe, expect, it } from "vitest";
import { formatGraphUrl, parseGraphUrl, type GraphUrl } from "@agentshub/core/graph/url";
import { walkF, we, wn } from "@agentshub/core/graph/testing/walks";
import type { WalkData } from "@agentshub/core/graph/view";
import { GraphExplorer } from "./GraphExplorer";

const plate = (text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0);

/** 161 nodes, so the view piles (over 150 besides the focus). */
function piledWalk(): WalkData {
  const docs = Array.from({ length: 140 }, (_, i) => wn(`file:d${String(i + 1).padStart(3, "0")}`));
  const cards = Array.from({ length: 20 }, (_, i) => wn(`card:c${String(i + 1).padStart(2, "0")}`));
  const others = [...docs, ...cards];
  return {
    focus: "task:F",
    mode: "neighbourhood",
    depth: 1,
    nodes: [wn("task:F"), ...others],
    edges: others.map((n, i) => we(String(i + 1), "task:F", n.ref, "links-to")),
    rules: [{ kind: "links-to", direction: "BOTH" }],
    nodesCapped: false,
    edgesTotal: others.length,
    edgesCapped: false,
  };
}

function Harness({ start, walkFor }: { start: string; walkFor: (u: GraphUrl) => WalkData }) {
  const [url, setUrl] = useState(() => parseGraphUrl(start));
  return (
    <GraphExplorer url={url} walk={walkFor(url)} loading={false} error={null} measure={plate} viewport={{ width: 1600, height: 900 }} onUrl={(next) => setUrl(parseGraphUrl(formatGraphUrl(next)))} onRefresh={() => undefined} changed={0} />
  );
}

const num = (s: string | null | undefined) => Number((s ?? "").replace(/,/g, "").match(/\d+/)?.[0] ?? Number.NaN);

/** Four numbers must agree: the footer total, the filter badge, the sum of checked rows and the canvas nodes
 * (drawn plus piled). */
function counts(root: HTMLElement) {
  const footer = num(root.querySelector('[data-footer="graph.footer.nodes"], [data-footer="graph.footer.nodesInPiles"]')?.textContent);
  const badge = num(root.querySelector('[data-badge="nodes"]')?.textContent);
  const rows = [...root.querySelectorAll<HTMLInputElement>("input[data-node-type]")].filter((i) => i.checked).reduce((s, i) => s + Number(i.dataset.count), 0);
  const marks = [...root.querySelectorAll<HTMLElement>(".ah-diagram [data-node]")];
  const canvas = marks.reduce((s, el) => s + (el.dataset.count !== undefined ? Number(el.dataset.count) : 1), 0);
  return { footer, badge, rows, canvas };
}

beforeEach(() => {
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});

describe("GraphSidebar", () => {
  it("footer = badge = sum of checked rows = drawn + piled", () => {
    // Depth 1 reaches F, A, B, C, D (5); depths 2 and 3 add G, Z, E, S, H (10); fact:U is reached by no edge.
    for (const [depth, want] of [
      [1, 5],
      [2, 10],
      [3, 10],
    ] as const) {
      const { container, unmount } = render(<Harness start={`?focus=task:F&depth=${depth}`} walkFor={(u) => walkF(u.depth)} />);
      expect(counts(container), `depth ${depth}`).toEqual({ footer: want, badge: want, rows: want, canvas: want });
      unmount();
    }
    // Fact unchecked at depth 2: B, C, G and S leave (10 - 4).
    const hidden = render(<Harness start="?focus=task:F&depth=2&hide=fact" walkFor={(u) => walkF(u.depth)} />);
    expect(counts(hidden.container)).toEqual({ footer: 6, badge: 6, rows: 6, canvas: 6 });
    hidden.unmount();
    const piled = render(<Harness start="?focus=task:F" walkFor={() => piledWalk()} />);
    expect(piled.container.querySelectorAll(".ah-diagram [data-count]")).toHaveLength(2);
    expect(counts(piled.container)).toEqual({ footer: 161, badge: 161, rows: 161, canvas: 161 });
  });

  it("an unchecked row shows its count", () => {
    const { container } = render(<Harness start="?focus=task:F&depth=2" walkFor={(u) => walkF(u.depth)} />);
    const fact = () => container.querySelector<HTMLInputElement>('input[data-node-type="fact"]')!;
    expect(fact().checked).toBe(true);
    fireEvent.click(fact());
    expect(fact().checked).toBe(false);
    // B, C, G and S are reached facts: the unchecked row still says 4.
    expect(fact().dataset.count).toBe("4");
    expect(fact().closest(".ah-graph__row")!.textContent).toContain("4");
    expect(counts(container)).toEqual({ footer: 6, badge: 6, rows: 6, canvas: 6 });
  });

  it("an unchecked edge row shows what it would add, and the walk nodes it cuts off are said in the footer", () => {
    const { container } = render(<Harness start="?focus=task:F&depth=2" walkFor={(u) => walkF(u.depth)} />);
    const mentions = () => container.querySelector<HTMLInputElement>('input[data-edge-type="mentions"]')!;
    fireEvent.click(mentions());
    expect(mentions().checked).toBe(false);
    // Without mentions F, A, B, C, G, Z and H stay. Of the mentions edges in view (B->H, A->H) the row says 2.
    expect(mentions().dataset.count).toBe("2");
    expect(mentions().closest(".ah-graph__row")!.textContent).toContain("2");
    expect(counts(container)).toEqual({ footer: 7, badge: 7, rows: 7, canvas: 7 });
    expect(container.querySelector('[data-footer="graph.footer.unreachable"]')?.textContent).toBe("3 only through hidden edge types");
  });
});

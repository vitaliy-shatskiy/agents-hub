// @vitest-environment jsdom
import { act, fireEvent, render } from "@testing-library/react";
import { useEffect, useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import type { AtlasViewId } from "@agentshub/core/atlas/views";
import { atlasHref, readAtlasHref } from "@agentshub/core/atlas/write";
import { nothingDrawn, opened } from "@agentshub/core/atlas/selection";
import { defaultAtlasUrl } from "@agentshub/core/atlas/url";
import { fixtures, home, mountAtlas, nothing, registered, resetPage, roundTrips, warmUpEach } from "../../testing/atlasSweep";
import { AtlasFrame } from "../AtlasFrame";
import { canvases } from "../AtlasScreen";
import type { AtlasCanvasProps } from "../types";
import { plate } from "./mountView";
vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

warmUpEach(registered);
afterEach(resetPage);

const stacking: [AtlasViewId, string][] = [
  ["landscape", "/atlas/landscape?zoom=far"],
  ["decisions", "/atlas/decisions?zoom=far"],
  ["hooks", "/atlas/hooks?zoom=far"],
  ["deployment", "/atlas/deployment?zoom=far&org=many"],
  ["project", "/atlas/project/many/container?zoom=far"],
];

describe("class B: a selection that names nothing drawn is nothing selected (every view of the registry)", () => {
  it("a selected stack does not outlive its level - Zoom in twice from Far leaves nothing selected, and no overlay at 1280 px", () => {
    for (const [view, start] of stacking)
      for (const width of [1920, 1280]) {
        const m = mountAtlas(start, { width });
        const stack = m.stack();
        expect(stack, view).not.toBeNull();
        fireEvent.click(stack as HTMLElement);
        expect(m.last()?.node, view).toBe((stack as HTMLElement).dataset.node);
        expect(m.right()?.querySelector("[data-stack-panel]"), `${view} ${width}`).not.toBeNull();
        for (let i = 0; i < 2; i++) {
          const zoom = m.button("Zoom in");
          expect(zoom, view).not.toBeNull();
          fireEvent.click(zoom as HTMLElement);
        }
        expect(m.last()?.zoom, view).toBe("near");
        expect(m.last()?.node, view).toBeNull();
        if (width === 1280) expect(m.right(), `${view}: no overlay`).toBeNull();
        else {
          expect(m.right()?.textContent, view).toContain(nothing());
          expect(m.right()?.querySelector("[data-stack-panel]"), view).toBeNull();
        }
        roundTrips(m, start);
        m.done();
      }
  });

  it("stale key, the cross-view case: a view that opens another view with a selection the target cannot hold - the push stands, the key leaves at once by a replace (Back returns to the first view, no stale twin in between)", () => {
    const Opener = (p: AtlasCanvasProps) => {
      useEffect(() => p.onDrawn?.(nothingDrawn), [p.onDrawn]);
      return <button type="button" data-open-hooks="" onClick={() => p.onUrl(opened({ ...defaultAtlasUrl("hooks"), node: "skill:no-hook-at-all" }), true)} />;
    };
    const m = mountAtlas("/atlas/landscape", { canvases: { ...canvases, landscape: Opener } });
    expect(m.writes).toHaveLength(0);
    fireEvent.click(m.root.querySelector("[data-open-hooks]") as HTMLElement);
    expect(m.writes.map((w) => [atlasHref(w.url), w.push])).toEqual([
      ["/atlas/hooks?hook=skill:no-hook-at-all", true],
      ["/atlas/hooks", false],
    ]);
    expect(m.right()?.textContent).toContain(nothing());
    roundTrips(m, "cross-view");
    m.done();
  });

  it("stale key, the hand-over: nothing is dropped before the view has said what it draws at THIS address, and a selection it still draws is never dropped (no write, no blink)", () => {
    let report: (() => void) | null = null;
    const Slow = (p: AtlasCanvasProps) => {
      report = () => p.onDrawn?.(nothingDrawn);
      return null;
    };
    const slow = mountAtlas("/atlas/landscape?node=skill:no-such-node", { canvases: { ...canvases, landscape: Slow } });
    expect(slow.writes).toHaveLength(0);
    act(() => (report as () => void)());
    expect(slow.writes.map((w) => [atlasHref(w.url), w.push])).toEqual([["/atlas/landscape", false]]);
    act(() => (report as () => void)());
    expect(slow.writes).toHaveLength(1);
    slow.done();
    const kept = mountAtlas("/atlas/landscape?zoom=near&node=skill:s3");
    expect(kept.writes).toHaveLength(0);
    const said: string[] = [];
    const seen = new MutationObserver(() => said.push(kept.right()?.getAttribute("data-selected") ?? ""));
    seen.observe(kept.root, { subtree: true, attributes: true, childList: true });
    fireEvent.keyDown(window, { key: "-" });
    seen.disconnect();
    expect(kept.writes.map((w) => [w.url.zoom, w.url.node, w.push])).toEqual([["middle", "skill:s3", false]]);
    expect(kept.right()?.getAttribute("data-selected")).toBe("node:skill:s3");
    expect(said.filter((x) => x !== "node:skill:s3")).toEqual([]);
    roundTrips(kept, "hand-over");
    kept.done();
  });

  it("stale key: a node read alone (past the cap) is not stale - nothing is written", () => {
    const alone = setOf("landscape", [rawNode("skill:far-away")]);
    function Capped() {
      const [url, setUrl] = useState(() => readAtlasHref("/atlas/landscape?zoom=near&node=skill:far-away"));
      const [writes, setWrites] = useState(0);
      return (
        <div data-writes={writes}>
          <AtlasFrame
            url={url}
            home={home}
            set={fixtures.landscape.set(url)}
            then={null}
            nodeSet={alone}
            loading={false}
            error={null}
            measure={plate}
            viewport={{ width: 1920, height: 1080 }}
            onUrl={(next) => (setWrites((n) => n + 1), setUrl(next))}
            onRefresh={() => undefined}
            regenerated={0}
            canvases={canvases}
            copy={() => Promise.resolve()}
          />
        </div>
      );
    }
    const r = render(<Capped />);
    expect(r.container.querySelector("[data-writes]")?.getAttribute("data-writes")).toBe("0");
    expect(r.container.querySelector(".ah-atlas__right")?.getAttribute("data-selected")).toBe("node:skill:far-away");
    r.unmount();
  });

  // One test per view that draws a stack: all views in one test exceeded the default timeout under load. The views
  // that draw none walk together.
  const unstacked: readonly AtlasViewId[] = ["data-model", "matrix", "dynamic"];
  const stacksAt = (view: AtlasViewId) => {
    let stacks = 0;
    for (const start of fixtures[view].starts) {
      const m = mountAtlas(start);
      const stack = m.stack();
      if (stack) {
        stacks++;
        const before = m.writes.length;
        fireEvent.click(stack);
        expect(m.right()?.getAttribute("data-selected"), start).toMatch(/^stack:/);
        expect(
          m.writes.slice(before).map((w) => w.url.node),
          start,
        ).toEqual([stack.dataset.node]);
      }
      m.done();
    }
    return stacks;
  };
  for (const view of registered.filter((v) => !unstacked.includes(v)))
    it(`stale key, ${view}: a stack that is drawn is not stale - nothing is written`, () => {
      expect(stacksAt(view), view).toBeGreaterThan(0);
    });
  it(`stale key, ${unstacked.join(", ")}: no start of these views draws a stack`, () => {
    for (const view of unstacked) expect(stacksAt(view), view).toBe(0);
  });

  it("a real selection opens the overlay at 1280 px: a node, a stack, a matrix cell, a scenario step", () => {
    for (const start of [
      "/atlas/landscape?zoom=near&node=skill:s3",
      "/atlas/matrix?row=solution-project:repo/App.csproj&col=solution-project:repo/A.csproj",
      "/atlas/matrix?row=solution-project:repo/B.csproj",
      "/atlas/dynamic/push?step=3",
      "/atlas/data-model?table=table:repo@ubt_Task",
    ]) {
      const m = mountAtlas(start, { width: 1280 });
      expect(m.right(), start).not.toBeNull();
      expect(m.right()?.textContent, start).not.toContain(nothing());
      m.done();
    }
    const m = mountAtlas("/atlas/landscape?zoom=far", { width: 1280 });
    fireEvent.click(m.stack() as HTMLElement);
    expect(m.right()?.querySelector("[data-stack-panel]")).not.toBeNull();
    m.done();
  });
});

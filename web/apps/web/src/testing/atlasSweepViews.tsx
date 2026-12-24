// Each view's sweep runs in its own worker.
import { fireEvent } from "@testing-library/react";
import { beforeAll, describe, expect, it } from "vitest";
import type { AtlasUrl } from "@agentshub/core/atlas/url";
import type { AtlasSet, AtlasViewId } from "@agentshub/core/atlas/views";
import { atlasHref, readAtlasHref } from "@agentshub/core/atlas/write";
import type { AtlasHitGroup } from "../atlas/types";
import { basename } from "node:path";
import { eachAlone, fireEverything, fixtures, keys, mountAtlas, nothing, registered, roundTrips, selectFirst, warmUp, type Mounted } from "./atlasSweep";

/** Read off the file's own name, so a file cannot sweep another view than it names. */
export function viewOfFile(file: string, half: "address" | "selection"): AtlasViewId {
  const name = basename(file);
  const view = registered.find((v) => name === `sweep.${v}.${half}.test.tsx`);
  if (view === undefined) throw new Error(`${name}: not sweep.<a registered view>.${half}.test.tsx (registered: ${registered.join(", ")})`);
  return view;
}

export function sweepAddress(file: string) {
  const view = viewOfFile(file, "address");
  beforeAll(() => warmUp([view]));
  describe("class A: every address a view writes reads back (every view of the registry)", () => {
    for (const start of fixtures[view]?.starts ?? [])
      it(`${view} at ${start}: its keys, its level switches, zoom and wheel, then every control it shows`, () => {
        // A key that wrote nothing and changed no markup leaves the page fresh, so the next key takes it.
        let page: Mounted | null = null;
        for (const key of keys) {
          const k: Mounted = page ?? mountAtlas(start);
          const html = document.body.innerHTML;
          const on = [k.stage(), k.nodes()[0] ?? null, k.root.querySelector<HTMLElement>(".ah-atlas__sheet [tabindex='0']")].filter((x): x is HTMLElement => x !== null);
          for (const el of on) fireEvent.keyDown(el, { key });
          fireEvent.keyDown(window, { key });
          roundTrips(k, `${start} key ${key}`);
          const fresh = k.writes.length === 0 && document.body.innerHTML === html;
          if (!fresh) k.done();
          page = fresh ? k : null;
        }
        page?.done();
        for (const deltaY of [-120, 120]) {
          const m = mountAtlas(start);
          m.stage()?.dispatchEvent(new WheelEvent("wheel", { deltaY, ctrlKey: true, bubbles: true, cancelable: true }));
          roundTrips(m, `${start} wheel ${deltaY}`);
          m.done();
        }
        const s = mountAtlas(start);
        if (s.stack()) {
          fireEvent.click(s.stack() as HTMLElement);
          for (const el of [...s.root.querySelectorAll<HTMLElement>("[data-stack-member]")].slice(0, 2)) fireEvent.click(el);
          if (s.stack()) fireEvent.click(s.stack() as HTMLElement);
          const zoom = s.root.querySelector<HTMLElement>("[data-stack-zoom]");
          if (zoom) fireEvent.click(zoom);
          if (s.stack()) fireEvent.keyDown(s.stack() as HTMLElement, { key: "Enter" });
          roundTrips(s, `${start} stack`);
        }
        s.done();
        const m = mountAtlas(start);
        fireEverything(m, start);
        m.done();
        // Synchronous CPU work: a loaded machine stretches the wall time far past the CPU time.
      }, 60_000);
  });

  describe("the rule: no control that is rendered enabled produces a writer refusal (every view of the registry)", () => {
    // Each control alone on a fresh page: in a row an early one may leave the page the later ones were on.
    const own = "[data-filter] input[type='checkbox'], .ah-atlas__toolbar button, .ah-atlas__toolbar [role='radio'], [data-atlas-asof] button";
    // One test per start: a fresh page per control adds up past the test timeout.
    for (const start of fixtures[view].starts)
      it(`${view} at ${start}: each filter row and toolbar control, alone on a fresh page, writes an address that reads back or writes nothing`, () => {
        const first = mountAtlas(start);
        const count = first.root.querySelectorAll(own).length;
        first.done();
        let fired = 0;
        for (let i = 0; i < count; i++) {
          const m = mountAtlas(start);
          const el = m.root.querySelectorAll<HTMLElement>(own)[i];
          if (el && !(el as HTMLButtonElement).disabled) {
            fireEvent.click(el);
            fired++;
          }
          roundTrips(m, `${start} control ${i} <${el?.tagName.toLowerCase()} ${el?.getAttribute("aria-label") ?? el?.closest("label")?.textContent ?? el?.textContent?.slice(0, 30) ?? ""}>`);
          m.done();
        }
        expect(fired, start).toBeGreaterThan(0);
      }, 60_000);
  });
}

const staleOf = ["node=stack:kind:gone", `node=${encodeURIComponent("skill:no-such-node")}`, "row=Gone", "col=Gone", "row=Gone&col=Gone", "step=99999"];
const firstNode = (view: AtlasViewId) => fixtures[view].set(readAtlasHref(fixtures[view].base)).nodes[0] as AtlasSet["nodes"][number];
const hidden = (view: AtlasViewId, zoom = "") => `${fixtures[view].base}?${zoom}node=${encodeURIComponent(firstNode(view).ref)}&hide=${encodeURIComponent(firstNode(view).kind)}`;
const notDrawn: Record<AtlasViewId, () => string[]> = {
  landscape: () => ["/atlas/landscape?zoom=near&node=skill:s3&hide=skill", hidden("landscape")],
  decisions: () => [hidden("decisions", "zoom=near&")],
  hooks: () => [hidden("hooks")],
  deployment: () => [hidden("deployment")],
  project: () => ["/atlas/project/agents-hub/container?node=component:AgentsHub.Modules.Tasks.TaskService", hidden("project")],
  "data-model": () => ["/atlas/data-model/Nope?table=table:repo@ubt_Task", hidden("data-model")],
  matrix: () => ["/atlas/matrix?node=solution-project:repo/A.csproj&row=Gone", `/atlas/matrix?node=${encodeURIComponent(firstNode("matrix").ref)}`],
  dynamic: () => [`/atlas/dynamic/push?node=${encodeURIComponent(firstNode("dynamic").ref)}`],
};

const hitsOf = (view: AtlasViewId): AtlasHitGroup => {
  const nodes = fixtures[view].set(readAtlasHref(fixtures[view].base)).nodes;
  const firsts = [...new Map([...nodes].reverse().map((n) => [n.kind, n])).values()];
  const hits = [...new Map([...firsts, ...nodes.slice(0, 6)].map((n) => [n.ref, n])).values()].map((n) => ({ ref: n.ref, kind: n.kind, key: n.key, label: n.label, work: n.work }));
  return { view, total: hits.length, hits };
};

export function sweepSelection(file: string) {
  const view = viewOfFile(file, "selection");
  beforeAll(() => warmUp([view]));
  describe("class B: a selection that names nothing drawn is nothing selected (every view of the registry)", () => {
    it(`${view}: a stale node, stack, row, column or step in a link is nothing selected - the inspector says so, no overlay opens, and the address is clean after one tick (one replace, no more)`, () => {
      const base = fixtures[view].base;
      for (const stale of staleOf) {
        const wide = mountAtlas(`${base}?${stale}`);
        expect(wide.right()?.textContent, `${view} ${stale}`).toContain(nothing());
        expect(wide.right()?.querySelector("[data-view-inspector]"), `${view} ${stale}`).toBeNull();
        expect(wide.root.querySelector("[aria-pressed='true'][data-node]"), `${view} ${stale}`).toBeNull();
        expect(
          wide.writes.map((w) => w.push),
          `${view} ${stale}`,
        ).toEqual([false]);
        expect(atlasHref(wide.last() as AtlasUrl), `${view} ${stale}`).toBe(atlasHref(readAtlasHref(base)));
        const box = wide.root.querySelector<HTMLInputElement>("[data-filter] input[type='checkbox']");
        if (box) {
          fireEvent.click(box);
          expect(wide.last(), `${view} ${stale}`).toMatchObject({ node: null, row: null, col: null, step: null });
          expect(wide.writes, `${view} ${stale}`).toHaveLength(2);
        }
        roundTrips(wide, `${base}?${stale}`);
        wide.done();
        const narrow = mountAtlas(`${base}?${stale}`, { width: 1280 });
        expect(narrow.right(), `${view} ${stale}: no overlay`).toBeNull();
        narrow.done();
      }
    });

    it(`${view}: a node of the set that the view does not draw - its kind hidden, or not at this level - is nothing selected: the inspector says so, no overlay, nothing pressed, and the next write drops it`, () => {
      for (const start of notDrawn[view]()) {
        const url = readAtlasHref(start);
        expect(
          fixtures[view].set(url).nodes.some((n) => n.ref === url.node),
          start,
        ).toBe(true);
        const wide = mountAtlas(start);
        expect(wide.right()?.textContent, start).toContain(nothing());
        expect(wide.root.querySelector("[aria-pressed='true'][data-node]"), start).toBeNull();
        const box = wide.root.querySelector<HTMLInputElement>("[data-filter] input[type='checkbox']");
        if (box) {
          fireEvent.click(box);
          expect(wide.last()?.node, start).toBeNull();
        }
        roundTrips(wide, start);
        wide.done();
        const narrow = mountAtlas(start, { width: 1280 });
        expect(narrow.right(), `${start}: no overlay`).toBeNull();
        narrow.done();
      }
    });
  });

  describe("a control of the frame selects only what the resolver answered for (every view of the registry)", () => {
    // One test per start: all starts in one test pass the test timeout.
    for (const start of fixtures[view].starts)
      it(`${view} at ${start}: every live button inside the inspector, with the start's own selection and with its first node selected - what is selected is what the address names`, () => {
        const fired = eachAlone(start, ".ah-atlas__right button") + eachAlone(start, ".ah-atlas__right button", {}, selectFirst);
        expect(fired, start).toBeGreaterThan(0);
      }, 120_000);

    it(`${view}: every overlay, as-of and banner control with a node selected - what is selected is what the address names`, () => {
      for (const start of [fixtures[view].base, ...fixtures[view].starts.filter((s) => s.includes("overlay=") || s.includes("asof="))])
        eachAlone(start, "[data-overlay], [data-atlas-asof] button, [data-atlas-asof] [role='radio']", {}, selectFirst);
    }, 120_000);

    it(`${view}: every search hit opens the view with what the view can select, or with nothing selected - never a named selection that is none`, () => {
      const search = [hitsOf(view)];
      expect(eachAlone("/atlas?q=x", "[data-hit]", { search })).toBe(search[0]?.hits.length);
    }, 120_000);
  });
}

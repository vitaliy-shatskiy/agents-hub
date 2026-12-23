// @vitest-environment jsdom
// The sweep cases that are not one view's; each view's own are in sweep.<view>.*.test.tsx (harness:
// src/testing/atlasSweep.tsx).
import { fireEvent } from "@testing-library/react";
import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AtlasUrl } from "@agentshub/core/atlas/url";
import { atlasHref, readAtlasHref, writeAtlasUrl } from "@agentshub/core/atlas/write";
import { changedView } from "@agentshub/core/atlas/selection";
import { signedItem, defaultAtlasUrl } from "@agentshub/core/atlas/url";
import { t } from "@agentshub/core/i18n/t";
import { viewOfFile } from "../../testing/atlasSweepViews";
import { fixtures, mountAtlas, registered, resetPage, roundTrips, warmUpEach } from "../../testing/atlasSweep";
import type { AtlasCanvasProps } from "../types";
import { useOnUrl } from "./viewHooks";
vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

warmUpEach(["landscape", "hooks", "project"]);
afterEach(resetPage);

describe("class A: every address a view writes reads back (every view of the registry)", () => {
  it("every registered view has a fixture, and every view with a fixture is registered", () => {
    expect([...registered].sort()).toEqual(Object.keys(fixtures).sort());
    const files = readdirSync(import.meta.dirname).filter((f) => /^sweep\..+\.test\.tsx$/.test(f) && f !== "sweep.test.tsx");
    expect(files.sort()).toEqual(registered.flatMap((v) => [`sweep.${v}.address.test.tsx`, `sweep.${v}.selection.test.tsx`]).sort());
    const call = (f: string) => (f.endsWith(".address.test.tsx") ? "sweepAddress" : "sweepSelection");
    for (const f of files) expect(readFileSync(join(import.meta.dirname, f), "utf8").match(/\bsweep(?:Address|Selection)\([^)]*\)/g), f).toEqual([`${call(f)}(import.meta.filename)`]);
    expect(viewOfFile("x/sweep.hooks.selection.test.tsx", "selection")).toBe("hooks");
    for (const bad of ["sweep.hooks.address.test.tsx", "sweep.nope.selection.test.tsx", "matrix"]) expect(() => viewOfFile(bad, "selection"), bad).toThrow(/not sweep\.<a registered view>\.selection/);
  });
});

describe("the rule: no control that is rendered enabled produces a writer refusal (every view of the registry)", () => {
  it("self-test: a deliberately bad state IS refused, and the sweep's page hears a control that asks for one", () => {
    const current = defaultAtlasUrl("landscape");
    const bad = { ...current, path: ["no", "path", "here"] };
    expect(atlasHref(bad)).toBeNull();
    expect(() => writeAtlasUrl(current, bad)).toThrow(/a write refused/);
    const quiet = vi.spyOn(console, "error").mockImplementation(() => undefined);
    expect(writeAtlasUrl(current, bad, false)).toMatchObject({ refused: true, url: current });
    quiet.mockRestore();
    function Bad(p: AtlasCanvasProps) {
      const write = useOnUrl(p);
      return (
        <button type="button" data-bad="" onClick={() => write(changedView(p.url, "path", { path: ["no", "path", "here"] }))}>
          bad
        </button>
      );
    }
    const m = mountAtlas("/atlas/landscape", { canvases: { landscape: Bad } });
    fireEvent.click(m.root.querySelector("[data-bad]") as HTMLElement);
    expect(m.refused.join(" ")).toMatch(/a write refused/);
    expect(m.writes).toEqual([]);
    expect(() => roundTrips(m, "bad")).toThrow();
    m.done();
  });
});

describe("class A, the instances", () => {
  it("Dash: a filter row whose word starts with a dash hides that word and not the word without it - in the picture, the rows and the address", () => {
    const m = mountAtlas("/atlas/hooks?org=dashes");
    const box = (word: string) => m.root.querySelector<HTMLInputElement>(`[data-filter='effects'] input[data-kind='${word}']`);
    const hook = (i: number) => m.root.querySelector(`[data-node="hook:PreToolUse:d${i}"]`);
    expect([box("observe")?.checked, box("-observe")?.checked]).toEqual([true, true]);
    fireEvent.click(box("-observe") as HTMLElement);
    expect(m.refused).toEqual([]);
    expect(m.last()?.effects).toEqual([signedItem("-observe", true)]);
    expect(atlasHref(m.last() as AtlasUrl)).toContain("effects=-%2Dobserve");
    expect([box("observe")?.checked, box("-observe")?.checked]).toEqual([true, false]);
    expect([hook(0) !== null, hook(1) !== null]).toEqual([true, false]);
    fireEvent.click(box("-observe") as HTMLElement);
    fireEvent.click(box("observe") as HTMLElement);
    expect(m.last()?.effects).toEqual(["-observe"]);
    expect([box("observe")?.checked, box("-observe")?.checked]).toEqual([false, true]);
    expect([hook(0) !== null, hook(1) !== null]).toEqual([false, true]);
    roundTrips(m, "dashes");
    m.done();
  });

  it("a filter row of any server word is a live control - the toggle is written, read back, and the row unchecks", () => {
    for (const word of ["add_context", "Block", "deny, then log"]) {
      const m = mountAtlas("/atlas/hooks?org=words");
      const boxOf = () => [...m.root.querySelectorAll<HTMLLabelElement>("[data-filter] label")].find((l) => (l.textContent ?? "").includes(word))?.querySelector<HTMLInputElement>("input[type='checkbox']") ?? null;
      expect(boxOf()?.checked, word).toBe(true);
      fireEvent.click(boxOf() as HTMLElement);
      expect(m.refused, word).toEqual([]);
      expect(m.last()?.effects, word).toEqual([`-${word}`]);
      expect(boxOf()?.checked, word).toBe(false);
      expect(readAtlasHref(atlasHref(m.last() as AtlasUrl) as string).effects, word).toEqual([`-${word}`]);
      fireEvent.click(boxOf() as HTMLElement);
      expect(m.last()?.effects, word).toEqual([]);
      roundTrips(m, word);
      m.done();
    }
  });

  it("a level key on /atlas/project (no project in the path) writes nothing; the level control is disabled and says why", () => {
    const m = mountAtlas("/atlas/project");
    for (const key of ["1", "2", "3", "4"]) fireEvent.keyDown(m.stage() as HTMLElement, { key });
    expect(m.hrefs()).toEqual([]);
    const radios = [...m.root.querySelectorAll<HTMLButtonElement>(".ah-atlas__toolbar [role='radio']")];
    expect(radios.length).toBeGreaterThan(0);
    for (const r of radios) {
      expect(r.disabled).toBe(true);
      expect(r.title).toBe(t("atlasProject.level.noProject"));
      fireEvent.click(r);
    }
    expect(m.hrefs()).toEqual([]);
    m.done();
    const k = mountAtlas("/atlas/project/agents-hub");
    fireEvent.keyDown(k.stage() as HTMLElement, { key: "2" });
    expect(k.hrefs()).toContain("/atlas/project/agents-hub/container");
    k.done();
  });

  it("a crumb of a project whose keys hold '/' opens that container, not a path split at the slash", () => {
    const m = mountAtlas("/atlas/project/sl/code/src%2Fhub/Hub%2FTasks/Hub%2FTasks.Service");
    const crumbs = [...m.root.querySelectorAll<HTMLButtonElement>(".ah-atlas__toolbar nav[aria-label='" + t("atlasProject.project.label") + "'] button")];
    expect(crumbs.map((c) => c.textContent)).toEqual(["sl", "Containers", "hub", "Hub/Tasks"]);
    fireEvent.click(crumbs[2] as HTMLElement);
    expect(m.last()?.path).toEqual(["sl", "component", "src/hub"]);
    expect(m.hrefs().at(-1)).toBe("/atlas/project/sl/component/src%2Fhub");
    m.done();
    const again = mountAtlas("/atlas/project/sl/code/src%2Fhub/Hub%2FTasks/Hub%2FTasks.Service");
    fireEvent.click([...again.root.querySelectorAll<HTMLButtonElement>(".ah-atlas__toolbar nav[aria-label='" + t("atlasProject.project.label") + "'] button")][3] as HTMLElement);
    expect(again.last()?.path).toEqual(["sl", "component", "src/hub", "Hub/Tasks"]);
    again.done();
  });
});

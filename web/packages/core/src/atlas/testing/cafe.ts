import { readFileSync } from "node:fs";
import { join } from "node:path";
import type { AtlasUnit } from "../units";
import { atlasSetOf, atlasViewOf, type AtlasSet, type AtlasViewId, type RawAtlasSet } from "../views";

/** The Cafe fixture set as the server returns it, per view. */
export const cafeFixturePath = join(import.meta.dirname, "..", "..", "..", "..", "..", "..", "tests", "AgentsHub.Atlas.Tests", "Fixtures", "atlas-cafe-set.json");

interface FixtureView extends RawAtlasSet {
  view: string;
  units: AtlasUnit[];
}
let cache: { view: AtlasViewId; set: AtlasSet; units: AtlasUnit[] }[] | null = null;

export function cafeSets(): { view: AtlasViewId; set: AtlasSet; units: AtlasUnit[] }[] {
  if (cache) return cache;
  const file = JSON.parse(readFileSync(cafeFixturePath, "utf8")) as { views: FixtureView[] };
  cache = file.views.map((v) => {
    const view = atlasViewOf(v.view);
    if (view === null) throw new Error(`atlas-cafe-set.json: unknown view ${v.view}`);
    return { view, set: atlasSetOf(view, v), units: v.units };
  });
  return cache;
}
export const cafeSet = (view: AtlasViewId): AtlasSet => {
  const s = cafeSets().find((x) => x.view === view);
  if (!s) throw new Error(`no cafe set for ${view}`);
  return s.set;
};

/** Which source checks a generation row says, and their verdict per view. */
import { atlasViewOf, type AtlasViewId } from "@agentshub/core/atlas/views";
import type { AtlasCheckOutcome, AtlasCheckRow, AtlasCheckVerdict, AtlasGenerationRow } from "./types";

/** A view whose check did not run for one organisation is never shown as checked. */
const rank = { "not-run": 2, changed: 1, unchanged: 0 } as const;

/** One verdict per view: the worst outcome, the changed sources summed, the first reason. */
function verdicts(run: readonly AtlasCheckRow[]): AtlasCheckVerdict[] {
  const byView = new Map<AtlasViewId, AtlasCheckVerdict>();
  for (const c of run) {
    const was = byView.get(c.view);
    if (was === undefined) {
      byView.set(c.view, { view: c.view, outcome: c.outcome, sourcesChanged: c.sourcesChanged, reason: c.reason });
      continue;
    }
    byView.set(c.view, {
      view: c.view,
      outcome: rank[c.outcome] > rank[was.outcome] ? c.outcome : was.outcome,
      sourcesChanged: was.sourcesChanged + c.sourcesChanged,
      reason: was.reason ?? c.reason,
    });
  }
  return [...byView.values()];
}

/** With more checks past the page its oldest run may be cut, so that run is dropped. One run records all its
 * checks at one instant. */
function wholeRuns(checks: readonly AtlasCheckRow[], more: boolean): readonly AtlasCheckRow[] {
  const oldest = checks.at(-1)?.at;
  return more && oldest !== undefined ? checks.filter((c) => c.at !== oldest) : checks;
}

/** A check belongs to the newest push at or before it that counted its organisation; a row without one carries
 * nothing, never a pass. `rows` and `checks` are newest first; `more`: the check page has more rows. */
export function withChecks(rows: readonly AtlasGenerationRow[], checks: readonly AtlasCheckRow[], more = false): AtlasGenerationRow[] {
  const pushes = rows.filter((g) => g.by === "push").map((g) => ({ g, at: Date.parse(g.at), orgs: new Set(g.orgs ?? []) }));
  const mine = new Map<AtlasGenerationRow, AtlasCheckRow[]>();
  for (const c of wholeRuns(checks, more)) {
    const at = Date.parse(c.at);
    const owner = pushes.find((p) => p.at <= at && p.orgs.has(c.orgId))?.g;
    if (owner !== undefined) mine.set(owner, [...(mine.get(owner) ?? []), c]);
  }
  return rows.map((g) => {
    const own = mine.get(g);
    const newest = own?.[0]?.at;
    return own === undefined || newest === undefined ? g : { ...g, checks: verdicts(own.filter((c) => c.at === newest)) };
  });
}

export const viewsOf = (names: readonly string[]): AtlasViewId[] => names.flatMap((n) => atlasViewOf(n) ?? []);

export const generationRow = (g: Omit<AtlasGenerationRow, "at" | "views" | "orgs" | "checks"> & { at: unknown; views: readonly string[]; countedOrgIds: readonly number[] }): AtlasGenerationRow => ({
  views: viewsOf(g.views),
  id: g.id,
  at: String(g.at),
  by: g.by,
  slots: g.slots,
  added: g.added,
  removed: g.removed,
  dropped: g.dropped,
  attrsChanged: g.attrsChanged,
  problems: g.problems,
  notes: g.notes,
  counted: g.counted,
  orgs: g.countedOrgIds,
});

const outcomes: readonly AtlasCheckOutcome[] = ["changed", "unchanged", "not-run"];

/** An unknown outcome reads as not run (never a pass); an unknown view is left out. */
export function checkRow(c: { at: unknown; view: string; outcome: string; sourcesChanged: number; reason: string | null | undefined; orgId: number }): AtlasCheckRow[] {
  const view = atlasViewOf(c.view);
  if (view === null) return [];
  const outcome = outcomes.find((o) => o === c.outcome) ?? "not-run";
  return [{ at: String(c.at), view, outcome, sourcesChanged: c.sourcesChanged, reason: c.reason ?? (outcome === c.outcome ? null : c.outcome), orgId: c.orgId }];
}

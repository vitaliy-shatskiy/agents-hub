import { t } from "../i18n/t";
import { byCodeUnit } from "../layout/geometry";
import { scenarioAttrs, type ScenarioAttrs } from "./attrs";
import type { ViewUrl } from "./url";
import type { AtlasSet } from "./views";

export interface ScenarioView {
  actors: { id: string; label: string; planned: boolean }[];
  /** `n` is the step's place (1..N), `source` the number its source gave; `steps` counts the whole section. */
  messages: ({ n: number; source: number; from: string; to: string; label: string; mono: boolean; state?: string; file: string | null; line: number | null } | { section: string; note: string; steps: number })[];
  shown: number;
  total: number;
  sections: { shown: number; total: number };
}
/** Steps per "Show more". */
export const scenarioStep = 20;
/** Participants drawn; past it the rest are one "others" actor (its label from the catalogue). */
export const scenarioActors = 6;
const others = "others";
/**
 * Steps numbered by place (1..N): source numbers only order them and may have gaps or repeats. Every step number
 * crossing a boundary (`step=`, the server's reads) is this place.
 */
export const orderedSteps = (a: ScenarioAttrs): (ScenarioAttrs["steps"][number] & { source: number })[] => [...a.steps].sort((x, y) => x.n - y.n).map((s, i) => ({ ...s, n: i + 1, source: s.n }));
/** A label that reads as code (an rpc, a method, a path) is set in mono. */
const codeLike = /^[A-Za-z_][\w.:/<>-]*(\(.*\))?$/;
const empty: ScenarioView = { actors: [], messages: [], shown: 0, total: 0, sections: { shown: 0, total: 0 } };

/**
 * `url.path[0]` names the scenario (none: the first by key). Shows `limit` steps (more when `step` needs it) under their
 * section titles; past `scenarioActors` the rest are one "others" actor.
 */
export function deriveScenario(set: AtlasSet, url: ViewUrl, limit: number, step: number | null = null): ScenarioView {
  const scenarios = set.nodes.filter((n) => n.kind === "scenario").sort((a, b) => byCodeUnit(a.key, b.key));
  const name = url.path[0];
  const node = name === undefined ? scenarios[0] : scenarios.find((n) => n.key === name || n.attrs.name === name);
  if (node === undefined) return empty;
  const r = scenarioAttrs(node.attrs);
  if (!r.ok) return empty;
  const a: ScenarioAttrs = r.value;
  const steps = orderedSteps(a);
  const listed = a.actors.length > 0 ? a.actors : [...new Set(steps.flatMap((s) => [s.from, s.to]))].map((id) => ({ id, label: id, planned: false }));
  const actors = listed.length <= scenarioActors ? [...listed] : [...listed.slice(0, scenarioActors - 1), { id: others, label: t("atlas.scenario.others"), planned: false }];
  const kept = new Set(actors.map((x) => x.id));
  const actorOf = (id: string) => (kept.has(id) ? id : others);
  const total = steps.length;
  const want = step !== null && step > limit ? Math.ceil(step / scenarioStep) * scenarioStep : limit;
  const shown = Math.max(0, Math.min(total, want));
  // the sections of the whole scenario: each run of steps under one name, by the number of its first step
  const runs = new Map<number, { name: string; steps: number }>();
  let run: { name: string; steps: number } | null = null;
  let section: string | null = null;
  for (const s of steps) {
    if (s.section !== null && s.section !== section) {
      run = { name: s.section, steps: 0 };
      runs.set(s.n, run);
    }
    section = s.section;
    if (s.section !== null && run !== null) run.steps++;
  }
  const messages: ScenarioView["messages"] = [];
  let sectionsShown = 0;
  for (const s of steps.slice(0, shown)) {
    const head = runs.get(s.n);
    if (head) {
      messages.push({ section: head.name, note: "", steps: head.steps });
      sectionsShown++;
    }
    messages.push({ n: s.n, source: s.source, from: actorOf(s.from), to: actorOf(s.to), label: s.label, mono: codeLike.test(s.label), ...(s.state !== null ? { state: s.state } : {}), file: s.file, line: s.line });
  }
  return { actors, messages, shown, total, sections: { shown: sectionsShown, total: runs.size } };
}

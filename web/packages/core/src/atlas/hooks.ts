import type { FilterRow } from "../graph/view";
import { byCodeUnit } from "../layout/geometry";
import { t } from "../i18n/t";
import { hookAttrs } from "./attrs";
import { bandCanvas, rowsOf, type AtlasCanvas, type CanvasContext, type CanvasGroup } from "./canvas";
import { kindTitle } from "./landscape";
import { pl } from "./plural";
import { signedWord, type ViewUrl } from "./url";
import type { AtlasNode, AtlasSet } from "./views";

/** Claude Code's hook events in the order they occur in a session; an event not listed comes after, by name. */
export const hookEvents: readonly string[] = ["SessionStart", "UserPromptSubmit", "PreToolUse", "PermissionRequest", "PostToolUse", "PostToolUseFailure", "Notification", "SubagentStart", "SubagentStop", "PreCompact", "Stop", "SessionEnd"];

export interface HookFacts {
  event: string;
  matcher: string;
  order: number | null;
  budgetMs: number;
  effect: string;
  impl: string;
}
/** The matcher of a hook that names none: every call. */
const anyMatcher = "*";
export const budgetText = (ms: number): string => (ms >= 1000 ? t("atlas.hooks.s", { n: ms / 1000 }) : t("atlas.hooks.ms", { n: ms }));
const factsOf = (n: AtlasNode) => hookFacts(n);

/** From the attributes; the event falls back to the key ("PreToolUse:name"). */
export function hookFacts(n: AtlasNode): HookFacts {
  const r = hookAttrs(n.attrs);
  if (r.ok) return { event: r.value.event, matcher: r.value.matcher ?? anyMatcher, order: r.value.order, budgetMs: r.value.budgetMs ?? 0, effect: r.value.effect ?? "none", impl: r.value.impl };
  const i = n.key.indexOf(":");
  return { event: i > 0 ? n.key.slice(0, i) : "", matcher: anyMatcher, order: null, budgetMs: 0, effect: "none", impl: "script" };
}

/** The scope of a declaring settings file: user, project, local or plugin; null for any other file. */
export function hookScope(path: string): "user" | "project" | "local" | "plugin" | null {
  const p = path.replace(/\\/g, "/");
  if (/(^|\/)settings\.local\.json$/.test(p)) return "local";
  if (/(^|\/)hooks\/hooks\.json$/.test(p)) return "plugin";
  if (!/(^|\/)settings\.json$/.test(p)) return null;
  return /^\.claude\//.test(p) ? "project" : "user";
}

/** The files declaring a hook (a handler in two settings files is one node), else its own source; each once. */
export function hookFiles(n: AtlasNode): string[] {
  const rows = n.attrRows.filter((r) => r.value !== null && typeof r.value.event === "string").map((r) => r.sourcePath);
  const all = rows.length > 0 ? rows : n.source ? [n.source.path] : [];
  return [...new Set(all.filter((x) => x !== ""))];
}
/** Each hook's place in its event by `order`, then name. */
export function hookNumbers(set: Pick<AtlasSet, "nodes">): Map<string, { event: string; n: number }> {
  const byEvent = new Map<string, { ref: string; order: number | null; label: string }[]>();
  for (const h of set.nodes) {
    if (h.kind !== "hook") continue;
    const f = factsOf(h);
    (byEvent.get(f.event) ?? byEvent.set(f.event, []).get(f.event)!).push({ ref: h.ref, order: f.order, label: h.label });
  }
  const out = new Map<string, { event: string; n: number }>();
  for (const [event, hooks] of byEvent) {
    hooks.sort((a, b) => (a.order ?? Number.MAX_SAFE_INTEGER) - (b.order ?? Number.MAX_SAFE_INTEGER) || byCodeUnit(a.label, b.label) || byCodeUnit(a.ref, b.ref));
    hooks.forEach((h, i) => out.set(h.ref, { event, n: i + 1 }));
  }
  return out;
}

/** The rules a hook enforces: the rules its scripts implement (hook -runs-> script -implements-> rule) and any rule it links to itself. */
function rulesOf(set: AtlasSet): Map<string, Set<string>> {
  const kind = new Map(set.nodes.map((n) => [n.ref, n.kind]));
  const out = new Map<string, Set<string>>();
  const implemented = new Map<string, string[]>();
  for (const e of set.edges) if (kind.get(e.to) === "rule") (implemented.get(e.from) ?? implemented.set(e.from, []).get(e.from)!).push(e.to);
  for (const e of set.edges) {
    if (kind.get(e.from) !== "hook") continue;
    const rules = out.get(e.from) ?? out.set(e.from, new Set()).get(e.from)!;
    if (kind.get(e.to) === "rule") rules.add(e.to);
    if (e.kind === "runs") for (const r of implemented.get(e.to) ?? []) rules.add(r);
  }
  return out;
}
export function hookRuleCounts(set: AtlasSet): Map<string, number> {
  return new Map([...rulesOf(set)].map(([h, rs]) => [h, rs.size]));
}
/** Hooks sharing a rule with `ref`, itself included. */
export function relatedHooks(set: AtlasSet, ref: string): Set<string> {
  const rules = rulesOf(set);
  const mine = rules.get(ref) ?? new Set<string>();
  const out = new Set([ref]);
  for (const [h, rs] of rules) for (const r of rs) if (mine.has(r)) out.add(h);
  return out;
}

const hookMargin = 24;

/** An `effects` / `impl` filter of the URL: "-x" hides x, a bare "x" keeps only the listed ones. */
const passes = (tokens: readonly string[], value: string) => {
  // the sign is read by `signedWord`: a word may itself start with a dash
  const said = tokens.map(signedWord);
  const only = said.filter((x) => !x.hidden).map((x) => x.word);
  return !said.some((x) => x.hidden && x.word === value) && (only.length === 0 || only.includes(value));
};

/**
 * One group per event in order; its hooks run together, so they are not numbered. Rules and scripts below; lines are
 * drawn only for the selected hook.
 */
export function deriveHooks(set: AtlasSet, url: ViewUrl, ctx: CanvasContext): AtlasCanvas {
  const src = ctx.diff?.union ?? set;
  const hooks = src.nodes.filter((n) => n.kind === "hook");
  const facts = new Map(hooks.map((h) => [h.ref, factsOf(h)]));
  const events = [...new Set(hooks.map((h) => (facts.get(h.ref) as HookFacts).event))].sort(
    (a, b) => (hookEvents.indexOf(a) < 0 ? hookEvents.length : hookEvents.indexOf(a)) - (hookEvents.indexOf(b) < 0 ? hookEvents.length : hookEvents.indexOf(b)) || byCodeUnit(a, b),
  );
  const keep = (n: AtlasNode) => {
    if (n.kind !== "hook") return true;
    const f = facts.get(n.ref) as HookFacts;
    return passes(url.effects, f.effect) && passes(url.impl, f.impl);
  };
  const kept = hooks.filter(keep);
  const groups: CanvasGroup[] = events.map((event, band) => {
    const inEvent = kept.filter((h) => (facts.get(h.ref) as HookFacts).event === event);
    // hooks of an event run together: the title names the longest budget, never a sum
    const budget = inEvent.reduce((s, h) => Math.max(s, (facts.get(h.ref) as HookFacts).budgetMs), 0);
    return { id: `event:${event}`, band, title: t(pl("atlas.hooks.group", inEvent.length), { event, count: inEvent.length, budget: budgetText(budget) }), type: "hook" };
  });
  const last = events.length;
  // a band each: a canvas line holds one frame
  groups.push({ id: "kind:rule", band: last, title: kindTitle("rule"), type: "rule" }, { id: "kind:script", band: last + 1, title: kindTitle("script"), type: "script" }, { id: "kind:other", band: last + 2, title: kindTitle("other") });
  const count = (values: string[]) => {
    const m = new Map<string, number>();
    for (const v of values) m.set(v, (m.get(v) ?? 0) + 1);
    return m;
  };
  const tokensOff = (tokens: readonly string[], all: string[]) => all.filter((v) => !passes(tokens, v));
  const effects = hooks.map((h) => (facts.get(h.ref) as HookFacts).effect);
  const impls = hooks.map((h) => (facts.get(h.ref) as HookFacts).impl);
  const filters: Record<string, FilterRow<string>[]> = {
    effects: rowsOf(count(effects), ["deny", "context", "observe", "none"], tokensOff(url.effects, [...new Set(effects)])),
    impl: rowsOf(count(impls), ["script", "host"], tokensOff(url.impl, [...new Set(impls)])),
  };
  // hooks a line: max(1, floor((W - 56) / 260)), each min(296, floor((W - 56) / n) - 20) wide, at least 200
  const room = ctx.viewport.width - 2 * hookMargin - 2 * 14 + 20;
  const perLine = Math.max(1, Math.floor(room / 260));
  const nodeW = Math.max(200, Math.min(296, Math.floor(room / perLine) - 20));
  return bandCanvas({
    view: "hooks",
    set,
    url,
    ctx,
    axis: "rows",
    kindOrder: ["hook", "rule", "script"],
    groups,
    groupOf: (n) => (n.kind === "hook" ? `event:${(facts.get(n.ref) as HookFacts).event}` : n.kind === "rule" || n.kind === "script" ? `kind:${n.kind}` : "kind:other"),
    keep,
    // flagged first: a hook, rule or script whose source changed after the generation (D169)
    flag: (n) => (n.sourceChanged !== null ? 1 : 0),
    quiet: () => true,
    filters,
    wrap: "fit",
    metrics: { nodeH: 52, widthSteps: [nodeW], cellGap: 20, channel: 8, groupPad: 14, groupPadLead: 26, groupGap: 20, margin: hookMargin, zoneRows: 12, busOffset: 0, entryMin: 0, frameMin: 28 + perLine * (nodeW + 20) - 20 },
  });
}

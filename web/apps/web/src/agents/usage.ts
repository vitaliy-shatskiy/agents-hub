import { formatDate } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import type { VizSlot } from "../ui/diagram/Legend";
import type { UsageRun, UsageTokens } from "./useAgentUsageQuery";

/** In page order; a class the snapshot adds follows in the order met. */
export const agentClasses = ["claude", "local", "3p", "credit"] as const;
export type AgentClass = (typeof agentClasses)[number];
export type ClassFilter = "all" | AgentClass;

/** A class keeps its colour whatever the filter hides; unknown classes share the eighth slot. */
const viz: Record<AgentClass, VizSlot> = { claude: 1, local: 4, "3p": 6, credit: 3 };
export const vizOf = (cls: string): VizSlot => viz[cls as AgentClass] ?? 8;

const known = (cls: string): cls is AgentClass => (agentClasses as readonly string[]).includes(cls);

export const classLabel = (cls: string) => (known(cls) ? t(`agents.class.${cls}`) : cls);

export function classesOf(names: Iterable<string>): string[] {
  const met = [...new Set(names)];
  return [...agentClasses.filter((c) => met.includes(c)), ...met.filter((c) => !known(c))];
}

export const isFailed = (r: UsageRun) => r.status !== "ok";

export const tokenSum = (x: UsageTokens | null) => (x ? x.in + x.out + x.cacheRead + x.cacheWrite : 0);

export interface Totals {
  runs: number;
  costUsd: number;
  estimated: boolean;
  tokens: UsageTokens;
  failed: number;
  failedUsd: number;
  failedEstimated: boolean;
  failedByClass: { cls: string; runs: number; costUsd: number }[];
}

export function totalsOf(runs: readonly UsageRun[]): Totals {
  const tokens: UsageTokens = { in: 0, out: 0, cacheRead: 0, cacheWrite: 0 };
  const failed = new Map<string, { runs: number; costUsd: number }>();
  let costUsd = 0;
  let estimated = false;
  let failedEstimated = false;
  for (const r of runs) {
    costUsd += r.costUsd;
    estimated ||= r.costEstimated;
    if (r.tokens) {
      tokens.in += r.tokens.in;
      tokens.out += r.tokens.out;
      tokens.cacheRead += r.tokens.cacheRead;
      tokens.cacheWrite += r.tokens.cacheWrite;
    }
    if (isFailed(r)) {
      const f = failed.get(r.cls) ?? { runs: 0, costUsd: 0 };
      f.runs += 1;
      f.costUsd += r.costUsd;
      failed.set(r.cls, f);
      failedEstimated ||= r.costEstimated;
    }
  }
  const failedByClass = classesOf(failed.keys()).map((cls) => ({ cls, ...failed.get(cls)! }));
  return {
    runs: runs.length,
    costUsd,
    estimated,
    tokens,
    failed: failedByClass.reduce((n, f) => n + f.runs, 0),
    failedUsd: failedByClass.reduce((n, f) => n + f.costUsd, 0),
    failedEstimated,
    failedByClass,
  };
}

const median = (sorted: readonly number[]) => {
  const mid = sorted.length >> 1;
  return sorted.length % 2 ? sorted[mid]! : (sorted[mid - 1]! + sorted[mid]!) / 2;
};

export interface GroupRow {
  model: string | null;
  effort: string | null;
  runs: number;
  meanUsd: number;
  medianUsd: number;
  maxUsd: number;
  estimated: boolean;
  tokens: number;
  failed: number;
  failedUsd: number;
}

export interface ClassGroup {
  cls: string;
  runs: number;
  rows: GroupRow[];
}

/** Class (page order), then model and effort by name, the missing ones first. */
export function groupsOf(runs: readonly UsageRun[]): ClassGroup[] {
  const byClass = new Map<string, Map<string, UsageRun[]>>();
  for (const r of runs) {
    const rows = byClass.get(r.cls) ?? new Map<string, UsageRun[]>();
    const k = JSON.stringify([r.model, r.effort]);
    rows.set(k, [...(rows.get(k) ?? []), r]);
    byClass.set(r.cls, rows);
  }
  return classesOf(byClass.keys()).map((cls) => {
    const rows = [...byClass.get(cls)!.values()].map((rs): GroupRow => {
      const costs = rs.map((r) => r.costUsd).sort((a, b) => a - b);
      const failed = rs.filter(isFailed);
      return {
        model: rs[0]!.model,
        effort: rs[0]!.effort,
        runs: rs.length,
        meanUsd: costs.reduce((a, b) => a + b, 0) / costs.length,
        medianUsd: median(costs),
        maxUsd: costs[costs.length - 1]!,
        estimated: rs.some((r) => r.costEstimated),
        tokens: rs.reduce((n, r) => n + tokenSum(r.tokens), 0),
        failed: failed.length,
        failedUsd: failed.reduce((n, r) => n + r.costUsd, 0),
      };
    });
    rows.sort((a, b) => (a.model ?? "").localeCompare(b.model ?? "") || (a.effort ?? "").localeCompare(b.effort ?? ""));
    return { cls, runs: rows.reduce((n, r) => n + r.runs, 0), rows };
  });
}

export interface Day {
  day: Date;
  runs: number;
  costUsd: number;
  byClass: Map<string, { runs: number; costUsd: number }>;
}

/** A run outside the range or without a time is left out. */
export function daysOf(runs: readonly UsageRun[], from: Date, now: Date): Day[] {
  const days: Day[] = [];
  for (let d = new Date(from.getFullYear(), from.getMonth(), from.getDate()); d <= now; d = new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1)) days.push({ day: d, runs: 0, costUsd: 0, byClass: new Map() });
  const at = new Map(days.map((d, i) => [formatDate(d.day), i]));
  for (const r of runs) {
    const i = r.ts === null ? undefined : at.get(formatDate(new Date(r.ts)));
    if (i === undefined) continue;
    const d = days[i]!;
    d.runs += 1;
    d.costUsd += r.costUsd;
    const c = d.byClass.get(r.cls) ?? { runs: 0, costUsd: 0 };
    c.runs += 1;
    c.costUsd += r.costUsd;
    d.byClass.set(r.cls, c);
  }
  return days;
}

export const usd = (v: number) => t("agents.usd", { value: v !== 0 && Math.abs(v) < 0.01 ? v.toFixed(4) : v.toFixed(2) });

const compact = new Intl.NumberFormat("en", { notation: "compact", maximumFractionDigits: 1 });
const whole = new Intl.NumberFormat("en");

export const count = (n: number) => compact.format(n);
export const exact = (n: number) => whole.format(n);

export function ageText(seconds: number): string {
  const minutes = Math.floor(seconds / 60);
  if (minutes < 1) return t("agents.age.now");
  if (minutes < 60) return t("agents.age.minutes", { n: minutes });
  const hours = Math.floor(minutes / 60);
  if (hours < 48) return t("agents.age.hours", { n: hours });
  return t("agents.age.days", { n: Math.floor(hours / 24) });
}

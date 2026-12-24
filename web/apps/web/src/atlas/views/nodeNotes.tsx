import type { ReactNode } from "react";
import type { NodeNote } from "@agentshub/core/atlas/canvas";
import { partsText } from "@agentshub/core/atlas/plural";
import { t } from "@agentshub/core/i18n/t";
import { Badge, Chip } from "../../ui/Chip";
import type { LegendItem } from "../../ui/diagram/Legend";

export const lineLegend: readonly LegendItem[] = [
  { kind: "line", label: t("atlasProject.legend.line") },
  { kind: "line", state: "selected", label: t("atlasProject.legend.selected") },
  { kind: "box", state: "planned", label: t("atlasProject.legend.planned") },
];

/** A value in words, never JSON. */
export function sayValue(v: unknown): string {
  if (v === null || v === undefined) return "-";
  if (typeof v === "string") return v;
  if (typeof v === "object" && !Array.isArray(v))
    return Object.entries(v as Record<string, unknown>)
      .map(([k, x]) => `${k} ${sayValue(x)}`)
      .join(", ");
  if (Array.isArray(v)) return v.map(sayValue).join(", ");
  return String(v);
}

export function factsOf(v: unknown): Record<string, string> {
  if (v === null || v === undefined) return {};
  if (typeof v === "object" && !Array.isArray(v)) return Object.fromEntries(Object.entries(v as Record<string, unknown>).map(([k, x]) => [k, sayValue(x)]));
  return { "": sayValue(v) };
}

export interface Mismatch {
  declared: unknown;
  observed: unknown;
  fact?: string | null;
}
const principals = ["hub", "owner"] as const;

const isRight = (v: string) => /^[RMF]$/.test(v);

/** A plain declared and observed pair on a resource with an access list is the hub account's right only when both
 * are access rights. */
export function mismatches(m: Mismatch | null, hasAccess: boolean): { who: "hub" | "owner" | "fact"; name?: string; declared: string; observed: string }[] {
  if (m === null) return [];
  const d = factsOf(m.declared);
  const o = factsOf(m.observed);
  const out: { who: "hub" | "owner" | "fact"; name?: string; declared: string; observed: string }[] = [];
  for (const k of [...new Set([...Object.keys(d), ...Object.keys(o)])].sort()) {
    const [dv, ov] = [d[k], o[k]];
    if (dv === undefined || ov === undefined || dv === ov) continue;
    const who = (principals as readonly string[]).includes(k) ? (k as "hub" | "owner") : k === "" && hasAccess && isRight(dv) && isRight(ov) ? "hub" : "fact";
    const name = who !== "fact" ? undefined : k !== "" ? k : (m.fact ?? undefined);
    out.push({ who, ...(name !== undefined ? { name } : {}), declared: dv, observed: ov });
  }
  return out;
}

const mismatchTip = (x: { who: "hub" | "owner" | "fact"; name?: string; declared: string; observed: string }) =>
  t("atlasProject.deploy.mismatchTip", { who: x.name ?? t(`atlasProject.deploy.who.${x.who}`), declared: x.declared, observed: x.observed });

export type Said = string | { tip: string; name: string };
export const tipOf = (x: Said): string => (typeof x === "string" ? x : x.tip);
export const nameOf = (x: Said): string => (typeof x === "string" ? x : x.name);

export function noteWords(note: NodeNote | undefined, mismatch: Mismatch | null = null): Said[] {
  if (!note) return [];
  const words: Said[] = [];
  if (note.deploy === "mismatch") {
    const all = mismatches(mismatch, !!note.access);
    words.push(...(all.length > 0 ? all.map(mismatchTip) : [t("atlasProject.deploy.mismatch")]));
  }
  if (note.deploy === "declared-only") words.push({ tip: t("atlasProject.deploy.declaredOnly"), name: t("atlasProject.deploy.declaredOnlyName") });
  if (note.deploy === "observed-only") words.push({ tip: t("atlasProject.deploy.observedOnlyTip"), name: t("atlasProject.deploy.observedOnlyName") });
  else if (note.tag) words.push(partsText([note.tag]));
  if (note.offSwitch) words.push(t("atlasProject.offSwitchTip", { name: note.offSwitch }));
  return words;
}

export function noteEnd(note: NodeNote | undefined, mismatch: Mismatch | null = null, tag = true): ReactNode {
  if (!note) return undefined;
  const parts: ReactNode[] = [];
  const all = note.deploy === "mismatch" ? mismatches(mismatch, !!note.access) : [];
  const facts = all.filter((x) => x.who === "fact");
  if (note.deploy === "mismatch" && (facts.length > 0 || all.length === 0))
    parts.push(
      <Chip key="mismatch" tone="error" icon="warning" title={facts.length > 0 ? facts.map(mismatchTip).join("\n") : t("atlasProject.deploy.mismatch")}>
        {t("atlasProject.deploy.mismatch")}
      </Chip>,
    );
  for (const who of principals) {
    const right = note.access?.[who] ?? null;
    const mis = all.find((x) => x.who === who);
    if (mis)
      parts.push(
        <Chip key={who} tone="error" icon="warning" title={mismatchTip(mis)}>
          {t(`atlasProject.deploy.${who}`, { right: right ?? mis.observed })}
        </Chip>,
      );
    else if (right !== null)
      parts.push(
        <Badge key={who} label={t(`atlasProject.deploy.${who}Tip`, { right })}>
          {t(`atlasProject.deploy.${who}`, { right })}
        </Badge>,
      );
  }
  if (note.tag && tag)
    parts.push(
      <Chip key="tag" variant="tag" icon={false}>
        {partsText([note.tag])}
      </Chip>,
    );
  if (note.count !== undefined) parts.push(<Badge key="count">{note.count}</Badge>);
  if (note.offSwitch)
    parts.push(
      <Chip key="off" variant="tag" icon={false} title={t("atlasProject.offSwitchTip", { name: note.offSwitch })}>
        {t("atlasProject.planned")}
      </Chip>,
    );
  return parts.length > 0 ? <>{parts}</> : undefined;
}

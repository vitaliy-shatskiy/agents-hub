import { t } from "../i18n/t";
import type { atlas } from "../i18n/en.atlas";

/** A key of the Atlas catalogue: a key without an entry does not type-check. */
export type AtlasKey = keyof typeof atlas;
/** A plural key's base: `atlas.unit.nodes` for `atlas.unit.nodes.one` / `.other`. */
export type PluralBase = { [K in AtlasKey]: K extends `${infer B}.one` ? B : never }[AtlasKey];
/** A two-count plural key's base: `atlas.footer.nodesInGroups` for `.one-one` ... `.other-other`. */
export type Plural2Base = { [K in AtlasKey]: K extends `${infer B}.one-one` ? B : never }[AtlasKey];

/** One message: a catalogue key and its arguments (the screen translates it). */
export interface AtlasPart {
  key: AtlasKey;
  args: Record<string, number | string>;
}

const form = (n: number) => (n === 1 ? "one" : "other");
/** The plural rule of the catalogue (English): `.one` for exactly 1, `.other` for every other count, 0 included. */
export const pl = (base: PluralBase, n: number): AtlasKey => `${base}.${form(n)}` as AtlasKey;
export const pl2 = (base: Plural2Base, a: number, b: number): AtlasKey => `${base}.${form(a)}-${form(b)}` as AtlasKey;

export function partsText(parts: readonly AtlasPart[]): string {
  return parts.map((p) => t(p.key, p.args)).join(t("atlas.footer.join"));
}

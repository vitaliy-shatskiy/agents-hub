import { t } from "../i18n/t";

/** A fact's state; stale is shown as `check`. */
export type Freshness = "fresh" | "check" | "retired";

/** The groups of one scope, counted apart (the server's `FactGroup`, lower case). */
export type FactGroup = "own" | "organisation" | "personal" | "everywhere";

/** The groups in the order the table and the footer show them. */
export const groupOrder: readonly FactGroup[] = ["own", "organisation", "personal", "everywhere"];

export const freshnessOrder: readonly Freshness[] = ["fresh", "check", "retired"];

/** The word of a state: the agents' word, "check" for a stale fact. */
export function freshnessWord(f: Freshness): string {
  return t(`facts.freshness.${f}`);
}

/** The columns that leave as the grid narrows, first hidden first. */
export const factColumnsFitOrder: readonly string[] = ["source", "project", "card", "verified", "type"];

/** The four fact types, as the server's `FactType` in lower case. */
export type FactType = "user" | "feedback" | "project" | "reference";
export const factTypes: readonly FactType[] = ["user", "feedback", "project", "reference"];

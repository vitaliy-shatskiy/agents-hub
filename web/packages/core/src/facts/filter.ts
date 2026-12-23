import { factTypes } from "./vocab";

/** `scope` names a project or an organisation, never both; neither = personal memory (D144). Empty `types` = every type. */
export interface FactsFilter {
  scope: { project: string | null; org: string | null };
  card: string | null;
  types: string[];
  stale: boolean;
  needsCheck: boolean;
  conflicts: boolean;
  fileOwned: boolean;
  personal: boolean;
  retired: boolean;
  text: string;
}

export interface FactsUrl {
  filter: FactsFilter;
  selected: string | null;
  tab: string | null;
  view: "facts" | "file" | null;
  asof: string | null;
}

/** The toolbar's project, else the personal memory; personal facts shown, retired hidden, no chip on. */
export function defaultFactsFilter(project: string | null): FactsFilter {
  return {
    scope: { project, org: null },
    card: null,
    types: [],
    stale: false,
    needsCheck: false,
    conflicts: false,
    fileOwned: false,
    personal: true,
    retired: false,
    text: "",
  };
}

const views: readonly NonNullable<FactsUrl["view"]>[] = ["facts", "file"];
const nonEmpty = (v: string | null): string | null => (v ? v : null);
const on = (v: string | null): boolean => v === "1";
/** The fact card's section tabs (Details, History); none = the card's default. */
export const factTabs: readonly string[] = ["details", "history"];

const instant = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.\d{1,9})?)?(?:Z|[+-](\d{2}):(\d{2}))$/;

/** A strict ISO 8601 instant: date, time and an offset (`Z` or `+hh:mm`), every field in range for its calendar
 * month (`2026-02-30` is refused, where `Date.parse` would roll it over). */
export function isInstant(v: string): boolean {
  const m = instant.exec(v);
  if (!m) return false;
  const [y, mo, d, h, mi, s, oh, om] = m.slice(1).map<number>((x) => (x === undefined ? 0 : Number(x)));
  const days = new Date(Date.UTC(y!, mo, 0)).getUTCDate();
  return mo! >= 1 && mo! <= 12 && d! >= 1 && d! <= days && h! <= 23 && mi! <= 59 && s! <= 59 && oh! <= 23 && om! <= 59;
}

/**
 * The Facts screen's URL state; bad values fall back to defaults, never throws. `memory=<organisation>` is the scope
 * (D27); `org` is the toolbar mode, not a scope. A project wins over an organisation (the server refuses both).
 */
export function parseFactsUrl(search: string): FactsUrl {
  const p = new URLSearchParams(search);
  const project = nonEmpty(p.get("project"));
  const types = p.getAll("type");
  const asof = p.get("asof");
  const view = p.get("view");
  const tab = p.get("tab");
  return {
    filter: {
      scope: { project, org: project ? null : nonEmpty(p.get("memory")) },
      card: nonEmpty(p.get("card")),
      types: types.length > 0 && types.every((x) => (factTypes as readonly string[]).includes(x)) ? types : [],
      stale: on(p.get("stale")),
      needsCheck: on(p.get("check")),
      conflicts: on(p.get("conflicts")),
      fileOwned: on(p.get("fileowned")),
      personal: p.get("personal") !== "0",
      retired: on(p.get("retired")),
      text: p.get("q") ?? "",
    },
    selected: nonEmpty(p.get("fact")),
    tab: tab && factTabs.includes(tab) ? tab : null,
    view: view && (views as readonly string[]).includes(view) ? (view as FactsUrl["view"]) : null,
    asof: asof && isInstant(asof) ? asof : null,
  };
}

/** The URL's search part ("" or "?..."): only what differs from the defaults, keys always in the same order. */
export function factsUrl(u: FactsUrl): string {
  const f = u.filter;
  const p = new URLSearchParams();
  if (f.scope.project) p.append("project", f.scope.project);
  else if (f.scope.org) p.append("memory", f.scope.org);
  if (f.card) p.append("card", f.card);
  for (const x of f.types) p.append("type", x);
  if (f.stale) p.append("stale", "1");
  if (f.needsCheck) p.append("check", "1");
  if (f.conflicts) p.append("conflicts", "1");
  if (f.fileOwned) p.append("fileowned", "1");
  if (!f.personal) p.append("personal", "0");
  if (f.retired) p.append("retired", "1");
  if (f.text) p.append("q", f.text);
  if (u.selected) p.append("fact", u.selected);
  if (u.tab) p.append("tab", u.tab);
  if (u.view) p.append("view", u.view);
  if (u.asof) p.append("asof", u.asof);
  const s = p.toString();
  return s ? `?${s}` : "";
}

/** The server's `FactFilterInput` variables: types upper case, empty as null; a project wins over the organisation. */
export function toFactFilterInput(f: FactsFilter): Record<string, unknown> {
  const scope: Record<string, string> = {};
  if (f.scope.project) scope.project = f.scope.project;
  else if (f.scope.org) scope.org = f.scope.org;
  return {
    scope,
    card: f.card,
    types: f.types.length > 0 ? f.types.map((x) => x.toUpperCase()) : null,
    staleOnly: f.stale,
    needsCheckOnly: f.needsCheck,
    conflictsOnly: f.conflicts,
    fileOwnedOnly: f.fileOwned,
    personal: f.personal,
    includeRetired: f.retired,
    text: f.text || null,
  };
}

import { liveStatuses, statusOrder, toGql, type DisplayStatus, type Priority, type Size } from "./vocab";

export type OrgScope = "all" | "personal" | "work";
export type TaskOrder = "number" | "updated" | "priority" | "newest";
export type Grouping = "none" | "status" | "project" | "type";
export type SavedViewId = "waiting" | "ready" | "in-progress" | "blocked" | "by-agent" | "recent";

/** `projects` / `statuses` null = all; an empty list is no condition, as on the server. `open` excludes blocked tasks. */
export interface TaskFilter {
  projects: string[] | null;
  org: OrgScope;
  statuses: DisplayStatus[] | null;
  types: string[];
  priorities: Priority[];
  sizes: Size[];
  labels: string[];
  readyOnly: boolean;
  blockedOnly: boolean;
  changedSince: string | null;
  changedBy: "owner" | "agent" | null;
  session: string | null;
  text: string;
}

export interface TasksUrl {
  filter: TaskFilter;
  view: "list" | "board";
  group: Grouping;
  order: TaskOrder;
  saved: SavedViewId | null;
  selected: string | null;
}

const orgs: readonly OrgScope[] = ["all", "personal", "work"];
const orders: readonly TaskOrder[] = ["number", "updated", "priority", "newest"];
const groupings: readonly Grouping[] = ["none", "status", "project", "type"];
const views: readonly TasksUrl["view"][] = ["list", "board"];
const savedViews: readonly SavedViewId[] = ["waiting", "ready", "in-progress", "blocked", "by-agent", "recent"];
const priorities: readonly Priority[] = ["P0", "P1", "P2", "P3", "P4"];
const sizes: readonly Size[] = ["XS", "S", "M", "L"];
const authors: readonly ("owner" | "agent")[] = ["owner", "agent"];

/** The toolbar's project (else all), the live statuses, nothing else. */
export function defaultFilter(project: string | null): TaskFilter {
  return {
    projects: project ? [project] : null,
    org: "all",
    statuses: [...liveStatuses],
    types: [],
    priorities: [],
    sizes: [],
    labels: [],
    readyOnly: false,
    blockedOnly: false,
    changedSince: null,
    changedBy: null,
    session: null,
    text: "",
  };
}

const defaults = (): TasksUrl => ({ filter: defaultFilter(null), view: "list", group: "none", order: "updated", saved: null, selected: null });

const one = <T extends string>(allowed: readonly T[], v: string | null): T | undefined => (v !== null && (allowed as readonly string[]).includes(v) ? (v as T) : undefined);
/** Every value of a repeated key when each one is allowed; a single unknown value drops the whole key. */
const all = <T extends string>(allowed: readonly T[] | null, vs: string[]): T[] | undefined => (vs.length > 0 && vs.every((v) => v !== "" && (allowed === null || (allowed as readonly string[]).includes(v))) ? (vs as T[]) : undefined);
const flag = (v: string | null): boolean | undefined => (v === "1" ? true : undefined);
const nonEmpty = (v: string | null): string | undefined => (v ? v : undefined);
/**
 * A calendar date or an instant with an offset; `Date.parse` alone accepts "1", rolls 02-30 over and reads offset-less
 * times as local.
 */
const isoDate = /^(\d{4})-(\d{2})-(\d{2})$/;
const isoInstant = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.\d{1,9})?)?(?:Z|[+-](\d{2}):(\d{2}))$/;
/** The numbered groups of a match as numbers; a group that did not take part reads 0. */
const numbers = (m: RegExpExecArray) => m.slice(1).map((g) => (g === undefined ? 0 : Number(g)));
const onCalendar = (y: number, m: number, d: number) => m >= 1 && m <= 12 && d >= 1 && d <= new Date(Date.UTC(y, m, 0)).getUTCDate();
export function strictSince(v: string | null): string | null {
  if (!v) return null;
  const date = isoDate.exec(v);
  if (date) {
    const [y = 0, m = 0, d = 0] = numbers(date);
    return onCalendar(y, m, d) ? v : null;
  }
  const t = isoInstant.exec(v);
  if (!t) return null;
  const [y = 0, mo = 0, d = 0, h = 0, min = 0, s = 0, oh = 0, om = 0] = numbers(t);
  return onCalendar(y, mo, d) && h < 24 && min < 60 && s < 60 && oh < 24 && om < 60 ? v : null;
}
/** a date means local midnight, an instant is sent as written */
const sinceInstant = (v: string | null): string | null => {
  if (!v) return null;
  const date = isoDate.exec(v);
  if (!date) return v;
  const [y = 0, m = 0, d = 0] = numbers(date);
  return new Date(y, m - 1, d).toISOString();
};
const sameList = (a: readonly string[] | null, b: readonly string[] | null) => a === b || (a !== null && b !== null && a.length === b.length && a.every((x, i) => x === b[i]));

/** The Tasks screen's URL state; an unknown or malformed value falls back to its default, never throws. */
export function parseTasksUrl(search: string): TasksUrl {
  const p = new URLSearchParams(search);
  const d = defaults();
  const projects = all(null, p.getAll("project")) ?? null;
  const status = p.getAll("status");
  const statuses = status.length === 1 && status[0] === "all" ? null : (all(statusOrder, status) ?? d.filter.statuses);
  const since = p.get("since");
  return {
    filter: {
      projects,
      org: one(orgs, p.get("org")) ?? d.filter.org,
      statuses,
      types: all(null, p.getAll("type")) ?? [],
      priorities: all(priorities, p.getAll("priority")) ?? [],
      sizes: all(sizes, p.getAll("size")) ?? [],
      labels: all(null, p.getAll("label")) ?? [],
      readyOnly: flag(p.get("ready")) ?? false,
      blockedOnly: flag(p.get("blocked")) ?? false,
      changedSince: strictSince(since),
      changedBy: one(authors, p.get("by")) ?? null,
      session: nonEmpty(p.get("session")) ?? null,
      text: p.get("q") ?? "",
    },
    view: one(views, p.get("view")) ?? d.view,
    group: one(groupings, p.get("group")) ?? d.group,
    order: one(orders, p.get("sort")) ?? d.order,
    saved: one(savedViews, p.get("saved")) ?? null,
    selected: nonEmpty(p.get("task")) ?? null,
  };
}

/** The URL's search part ("" or "?..."): only what differs from the defaults, keys always in the same order. */
export function tasksUrl(u: TasksUrl): string {
  const d = defaults();
  const f = u.filter;
  const p = new URLSearchParams();
  for (const k of f.projects ?? []) p.append("project", k);
  if (f.org !== d.filter.org) p.append("org", f.org);
  if (f.statuses === null || f.statuses.length === 0) p.append("status", "all");
  else if (!sameList(f.statuses, d.filter.statuses)) for (const s of f.statuses) p.append("status", s);
  for (const x of f.types) p.append("type", x);
  for (const x of f.priorities) p.append("priority", x);
  for (const x of f.sizes) p.append("size", x);
  for (const x of f.labels) p.append("label", x);
  if (f.readyOnly) p.append("ready", "1");
  if (f.blockedOnly) p.append("blocked", "1");
  if (f.changedSince) p.append("since", f.changedSince);
  if (f.changedBy) p.append("by", f.changedBy);
  if (f.session) p.append("session", f.session);
  if (f.text) p.append("q", f.text);
  if (u.view !== d.view) p.append("view", u.view);
  if (u.group !== d.group) p.append("group", u.group);
  if (u.order !== d.order) p.append("sort", u.order);
  if (u.saved) p.append("saved", u.saved);
  if (u.selected) p.append("task", u.selected);
  const s = p.toString();
  return s ? `?${s}` : "";
}

const listOrNull = <T>(xs: readonly T[] | null): T[] | null => (xs && xs.length > 0 ? [...xs] : null);

/** The `TaskFilterInput` variables: enums upper case, an empty list or text as null (no condition). */
/** A text the hub reads as a task id ("DEMO-12" in any case, or a bare number): an id names one task whatever its status. */
export const isTaskIdText = (text: string | null | undefined): boolean => /^\s*(?:[A-Za-z][A-Za-z0-9]{1,9}-)?[0-9]{1,18}\s*$/.test(text ?? "");

export function toFilterInput(f: TaskFilter): Record<string, unknown> {
  return {
    projects: listOrNull(f.projects),
    org: f.org.toUpperCase(),
    // an id text drops the status filter: the hub answers that task whatever its status, and an id no task has searches the
    // words in every status, so the list, the board's columns and its counts agree
    statuses: f.statuses && f.statuses.length > 0 && !isTaskIdText(f.text) ? f.statuses.map(toGql) : null,
    types: listOrNull(f.types),
    priorities: listOrNull(f.priorities),
    sizes: listOrNull(f.sizes),
    labels: listOrNull(f.labels),
    readyOnly: f.readyOnly,
    blockedOnly: f.blockedOnly,
    changedSince: sinceInstant(f.changedSince),
    changedBy: f.changedBy ? f.changedBy.toUpperCase() : null,
    changedBySession: f.session,
    text: f.text || null,
  };
}

/**
 * The filter bar's fields in order. Project and Org are scope chips; readyOnly, blockedOnly and session serve saved
 * views and links.
 */
export type BarField = "status" | "priority" | "type" | "labels" | "by" | "size" | "since" | "text";
export const barFields: readonly BarField[] = ["status", "priority", "type", "labels", "by", "size", "since", "text"];

/** Whether a bar field carries a value: it differs from the default filter (Status: from the live statuses). */
export function fieldActive(f: TaskFilter, field: BarField): boolean {
  switch (field) {
    case "status":
      return !sameList(f.statuses, liveStatuses);
    case "priority":
      return f.priorities.length > 0;
    case "type":
      return f.types.length > 0;
    case "labels":
      return f.labels.length > 0;
    case "by":
      return f.changedBy !== null;
    case "size":
      return f.sizes.length > 0;
    case "since":
      return f.changedSince !== null;
    case "text":
      return f.text !== "";
  }
}

/** The bar fields that carry a value, in the bar's order (the chips; the footer counts them). */
export const activeFields = (f: TaskFilter): BarField[] => barFields.filter((x) => fieldActive(f, x));

/** The patch that removes a bar field (back to the default: Status to the live statuses). */
export function clearField(field: BarField): Partial<TaskFilter> {
  switch (field) {
    case "status":
      return { statuses: [...liveStatuses] };
    case "priority":
      return { priorities: [] };
    case "type":
      return { types: [] };
    case "labels":
      return { labels: [] };
    case "by":
      return { changedBy: null };
    case "size":
      return { sizes: [] };
    case "since":
      return { changedSince: null };
    case "text":
      return { text: "" };
  }
}

/** "Changed by" as a set: owner, agent; one value is that author, both or none no condition. */
export const changedByOf = (picked: readonly string[]): TaskFilter["changedBy"] => (picked.length === 1 && (picked[0] === "owner" || picked[0] === "agent") ? picked[0] : null);

export type SincePreset = "today" | "3d" | "7d";
const pad = (n: number) => String(n).padStart(2, "0");
/** The calendar date (local) `days` before `now`: `2026-10-08`. */
export const dateBefore = (now: Date, days: number): string => {
  const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() - days);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
};
const presetDays: Record<SincePreset, number> = { today: 0, "3d": 3, "7d": 7 };
/** "Changed since" one-of: today, 3 or 7 days back as a calendar date (local midnight). */
export const sinceOf = (preset: SincePreset, now: Date): string => dateBefore(now, presetDays[preset]);
/** The preset a `changedSince` value is, if it is one (else a saved view's or a link's own date). */
export const presetOf = (since: string | null, now: Date): SincePreset | null => (since === null ? null : ((Object.keys(presetDays) as SincePreset[]).find((p) => sinceOf(p, now) === since) ?? null));

const day = 24 * 60 * 60 * 1000;

/** A saved view over the scope of `base`; mirrors `TaskListQueries.SavedViews`. */
export function savedViewFilter(id: SavedViewId, base: TaskFilter, now: Date): TaskFilter {
  const f: TaskFilter = { ...defaultFilter(null), projects: base.projects ? [...base.projects] : null, org: base.org };
  switch (id) {
    case "waiting":
      return { ...f, labels: ["needs-owner"] };
    case "ready":
      return { ...f, statuses: null, readyOnly: true };
    case "in-progress":
      return { ...f, statuses: ["in_progress"] };
    case "blocked":
      return { ...f, statuses: ["blocked"] };
    case "by-agent":
      return { ...f, labels: ["by-agent"] };
    case "recent":
      return { ...f, statuses: null, changedSince: new Date(now.getTime() - day).toISOString() };
  }
}

/** The order a saved view opens in; null = the list keeps its own. */
export const savedViewOrder: Record<SavedViewId, TaskOrder | null> = {
  waiting: null,
  ready: null,
  "in-progress": null,
  blocked: null,
  "by-agent": "newest",
  recent: null,
};

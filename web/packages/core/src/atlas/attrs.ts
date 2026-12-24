/** Attribute objects of Atlas nodes and edges (D165): merging the origins and typed readers per view. A reader returns `ok: false` with
 * the field it could not read (the inspector then says "not derived"), never throws. */

export type AttrRead<T> = { ok: true; value: T } | { ok: false; field: string };
type Obj = Readonly<Record<string, unknown>>;

export function parseJsonObject(json: string): Obj | null {
  try {
    const v: unknown = JSON.parse(json);
    return typeof v === "object" && v !== null && !Array.isArray(v) ? (v as Obj) : null;
  } catch {
    return null;
  }
}

/** The origins' objects as one: for a key two origins write, the first by `originOrder` wins (an origin not in the order after every
 * listed one, by code unit); the inspector keeps `byOrigin` to list both. */
export function mergeAttrs(byOrigin: Readonly<Record<string, Obj>>, originOrder: readonly string[]): Record<string, unknown> {
  const rank = (o: string) => {
    const i = originOrder.indexOf(o);
    return i < 0 ? originOrder.length : i;
  };
  const origins = Object.keys(byOrigin).sort((a, b) => rank(a) - rank(b) || (a < b ? -1 : a > b ? 1 : 0));
  const out: Record<string, unknown> = {};
  for (const o of origins) for (const [k, v] of Object.entries(byOrigin[o] as Obj)) if (!Object.prototype.hasOwnProperty.call(out, k)) out[k] = v;
  return out;
}

export interface HookAttrs {
  event: string;
  order: number;
  matcher: string | null;
  budgetMs: number | null;
  effect: string | null;
  impl: "script" | "host" | "command";
  implKind: string | null;
  failPolicy: string | null;
}
export interface TableColumn {
  name: string;
  type: string;
  key: "pk" | "fk" | null;
}
export interface TableAttrs {
  module: string | null;
  columns: readonly TableColumn[];
  indexes: readonly unknown[];
  checks: readonly unknown[];
  migration: string | null;
}
export interface TableRef {
  column: string;
  soft: boolean;
}
export interface PackageAttrs {
  version: string | null;
  overrides: readonly { project: string; version: string }[];
}
export interface ProjectAttrs {
  test: boolean;
}
export type DecisionState = "in-code" | "amended" | "superseded";
export const decisionStates: readonly DecisionState[] = ["in-code", "amended", "superseded"];
/** What a C4 container is built as (D190). */
export const containerRoles = ["process", "store", "endpoint", "files", "index", "client"] as const;
export const plannedC4 = ["external", "container", "store"] as const;
export interface DecisionAttrs {
  summary: string | null;
  state: DecisionState;
  successor: string | null;
  area: string | null;
  amendedBy: readonly string[];
}
export interface ComponentMethod {
  name: string;
  line: number | null;
  rpcs: readonly string[];
  tables: readonly string[];
}
export interface ComponentAttrs {
  kind: string | null;
  namespace: string | null;
  project: string | null;
  registered: boolean | readonly string[];
  methods: readonly ComponentMethod[];
  methodsTotal: number;
}
export interface ContainerAttrs {
  role: string | null;
}
export interface ScenarioStep {
  n: number;
  from: string;
  to: string;
  label: string;
  kind: string | null;
  file: string | null;
  line: number | null;
  section: string | null;
  state: string | null;
  /** The one node the step names, `kind:key` (D34); null when it names none or several. */
  node: string | null;
}
export interface ScenarioAttrs {
  name: string;
  actors: readonly { id: string; label: string; planned: boolean }[];
  steps: readonly ScenarioStep[];
}
export type DeployState = "declared" | "observed" | "both" | "mismatch" | "not observed" | "not derived";
export interface DeployAttrs {
  declared: unknown;
  installed: unknown;
  observed: unknown;
  state: DeployState;
  access: { hub: string | null; owner: string | null } | null;
  /** The name of a plain declared / observed value ("Start type"); null when the probe names none. */
  fact: string | null;
}
export interface CommitAttrs {
  lastCommitAt: string | null;
  commitDays: readonly string[];
  commits30: number; // commit dates in the 30 days up to `at` (that day and the 29 before it)
  daysAgo: number | null; // whole UTC days from the last commit at or before `at`; null with none
}

/** A field the reader cannot read: thrown inside a reader, returned as `{ ok: false, field }` by `read`. */
class Malformed extends Error {
  constructor(readonly field: string) {
    super(`malformed attribute: ${field}`);
  }
}
const bad = (field: string): never => {
  throw new Malformed(field);
};
function read<T>(f: () => T): AttrRead<T> {
  try {
    return { ok: true, value: f() };
  } catch (e) {
    if (e instanceof Malformed) return { ok: false, field: e.field };
    throw e;
  }
}
const isObj = (v: unknown): v is Obj => typeof v === "object" && v !== null && !Array.isArray(v);
const absent = (v: unknown) => v === undefined || v === null;
const str = (v: unknown, field: string): string => (typeof v === "string" ? v : bad(field));
const optStr = (v: unknown, field: string): string | null => (absent(v) ? null : str(v, field));
const int = (v: unknown, field: string, min = 0): number => (typeof v === "number" && Number.isInteger(v) && v >= min ? v : bad(field));
const optInt = (v: unknown, field: string, min = 0): number | null => (absent(v) ? null : int(v, field, min));
const optBool = (v: unknown, field: string): boolean => (absent(v) ? false : typeof v === "boolean" ? v : bad(field));
const arr = (v: unknown, field: string): readonly unknown[] => (Array.isArray(v) ? v : bad(field));
const optArr = (v: unknown, field: string): readonly unknown[] => (absent(v) ? [] : arr(v, field));
const obj = (v: unknown, field: string): Obj => (isObj(v) ? v : bad(field));
const strs = (v: unknown, field: string): string[] => arr(v, field).map((x) => str(x, field));
function oneOf<T extends string>(v: unknown, field: string, values: readonly T[]): T {
  return typeof v === "string" && (values as readonly string[]).includes(v) ? (v as T) : bad(field);
}

/** A hook: `order` is its firing order in its event. */
export const hookAttrs = (a: Obj): AttrRead<HookAttrs> =>
  read(() => ({
    event: str(a.event, "event"),
    order: int(a.order, "order"),
    matcher: optStr(a.matcher, "matcher"),
    budgetMs: absent(a.budgetMs) ? null : typeof a.budgetMs === "number" && a.budgetMs >= 0 ? a.budgetMs : bad("budgetMs"),
    effect: optStr(a.effect, "effect"),
    impl: oneOf(a.impl, "impl", ["script", "host", "command"] as const),
    implKind: optStr(a.implKind, "implKind"),
    failPolicy: optStr(a.failPolicy, "failPolicy"),
  }));

export const tableAttrs = (a: Obj): AttrRead<TableAttrs> =>
  read(() => ({
    module: optStr(a.module, "module"),
    columns: arr(a.columns, "columns").map((c) => {
      const o = obj(c, "columns");
      return { name: str(o.name, "columns"), type: str(o.type, "columns"), key: absent(o.key) ? null : oneOf(o.key, "columns", ["pk", "fk"] as const) };
    }),
    indexes: optArr(a.indexes, "indexes"),
    checks: optArr(a.checks, "checks"),
    migration: optStr(a.migration, "migration"),
  }));

/** A `references` edge between two tables: every foreign key between them. */
export const edgeRefs = (a: Obj): AttrRead<readonly TableRef[]> =>
  read(() =>
    arr(a.refs, "refs").map((r) => {
      const o = obj(r, "refs");
      return { column: str(o.column, "refs"), soft: typeof o.soft === "boolean" ? o.soft : bad("refs") };
    }),
  );

/** A package: `version` from the central props, `overrides` per project. */
export const packageAttrs = (a: Obj): AttrRead<PackageAttrs> =>
  read(() => ({
    version: optStr(a.version, "version"),
    overrides: optArr(a.overrides, "overrides").map((x) => {
      const o = obj(x, "overrides");
      return { project: str(o.project, "overrides"), version: str(o.version, "overrides") };
    }),
  }));

export const projectAttrs = (a: Obj): AttrRead<ProjectAttrs> => read(() => ({ test: optBool(a.test, "test") }));

export const decisionAttrs = (a: Obj): AttrRead<DecisionAttrs> =>
  read(() => ({
    summary: optStr(a.summary, "summary"),
    state: oneOf(a.state, "state", decisionStates),
    successor: optStr(a.successor, "successor"),
    area: optStr(a.area, "area"),
    amendedBy: absent(a.amendedBy) ? [] : typeof a.amendedBy === "string" ? [a.amendedBy] : strs(a.amendedBy, "amendedBy"),
  }));

/** A C4 component: `methods` lists at most 100, `methodsTotal` counts all of them. */
export const componentAttrs = (a: Obj): AttrRead<ComponentAttrs> =>
  read(() => {
    const methods = optArr(a.methods, "methods").map((m) => {
      const o = obj(m, "methods");
      return { name: str(o.name, "methods"), line: optInt(o.line, "methods", 0), rpcs: absent(o.rpcs) ? [] : strs(o.rpcs, "methods"), tables: absent(o.tables) ? [] : strs(o.tables, "methods") };
    });
    const total = absent(a.methodsTotal) ? methods.length : int(a.methodsTotal, "methodsTotal");
    if (total < methods.length) bad("methodsTotal");
    const registered = absent(a.registered) ? false : typeof a.registered === "boolean" ? a.registered : strs(a.registered, "registered");
    return { kind: optStr(a.kind, "kind"), namespace: optStr(a.namespace, "namespace"), project: optStr(a.project, "project"), registered, methods, methodsTotal: total };
  });

/** What a C4 container or system is built as: `role`, else a planned node's `c4`. */
export const containerAttrs = (a: Obj): AttrRead<ContainerAttrs> => read(() => ({ role: absent(a.role) ? (absent(a.c4) ? null : oneOf(a.c4, "c4", plannedC4)) : oneOf(a.role, "role", containerRoles) }));

/** A scenario; an actor is a name or `{ id, label, planned }`. */
export const scenarioAttrs = (a: Obj): AttrRead<ScenarioAttrs> =>
  read(() => ({
    name: str(a.name, "name"),
    actors: optArr(a.actors, "actors").map((x) => {
      if (typeof x === "string") return { id: x, label: x, planned: false };
      const o = obj(x, "actors");
      const id = str(o.id, "actors");
      return { id, label: absent(o.label) ? id : str(o.label, "actors"), planned: optBool(o.planned, "actors") };
    }),
    steps: arr(a.steps, "steps").map((x) => {
      const o = obj(x, "steps");
      return {
        n: int(o.n, "steps", 1),
        from: str(o.from, "steps"),
        to: str(o.to, "steps"),
        label: str(o.label, "steps"),
        kind: optStr(o.kind, "steps"),
        file: optStr(o.file, "steps"),
        line: optInt(o.line, "steps", 0),
        section: optStr(o.section, "steps"),
        state: optStr(o.state, "steps"),
        node: optStr(o.node, "steps"),
      };
    }),
  }));

const deployStates = ["declared", "observed", "both", "mismatch", "not observed", "not derived"] as const;
export const deployAttrs = (a: Obj): AttrRead<DeployAttrs> =>
  read(() => {
    let access: DeployAttrs["access"] = null;
    if (!absent(a.access)) {
      const o = obj(a.access, "access");
      access = { hub: optStr(o.hub, "access"), owner: optStr(o.owner, "access") };
    }
    return { declared: a.declared ?? null, installed: a.installed ?? null, observed: a.observed ?? null, state: oneOf(a.state, "state", deployStates), access, fact: typeof a.fact === "string" && a.fact !== "" ? a.fact : null };
  });

const DAY = 86_400_000;
/** The UTC day number of an ISO date or instant; NaN when it is none. */
const dayOf = (s: string): number => (/^\d{4}-\d{2}-\d{2}($|T)/.test(s) ? Math.floor(Date.parse(s.length === 10 ? `${s}T00:00:00Z` : s) / DAY) : Number.NaN);

/**
 * The commit overlay (D175): commits of the 30 days up to `at` and whole days since the last one; an invalid `at` reads
 * as the field "at".
 */
export const commitAttrs = (a: Obj, at: string): AttrRead<CommitAttrs> =>
  read(() => {
    const lastCommitAt = optStr(a.lastCommitAt, "lastCommitAt");
    const commitDays = absent(a.commitDays) ? [] : strs(a.commitDays, "commitDays");
    const today = dayOf(at);
    if (Number.isNaN(today)) bad("at");
    const days = commitDays.map((d) => (Number.isNaN(dayOf(d)) ? bad("commitDays") : dayOf(d)));
    const last = lastCommitAt === null ? Number.NaN : dayOf(lastCommitAt);
    if (lastCommitAt !== null && Number.isNaN(last)) bad("lastCommitAt");
    const commits30 = days.filter((d) => today - d >= 0 && today - d < 30).length;
    const before = [...days, ...(Number.isNaN(last) ? [] : [last])].filter((d) => d <= today);
    return { lastCommitAt, commitDays, commits30, daysAgo: before.length === 0 ? null : today - Math.max(...before) };
  });

import { writeAlone, type ViewWrite } from "./selection";
import { defaultAtlasUrl, formatAtlasUrl, normalSigned, parseAtlasUrl, type AtlasUrl } from "./url";

export const splitHref = (href: string): [string, string] => {
  const i = href.indexOf("?");
  return i < 0 ? [href, ""] : [href.slice(0, i), href.slice(i)];
};
export const readAtlasHref = (href: string): AtlasUrl => parseAtlasUrl(...splitHref(href));

const text = (v: string | null) => (v ? v : null);
const list = (vs: readonly string[]) => [...new Set(vs)].filter((v) => v !== "").sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));

/** The canonical form of a state; a value no address can hold stays, and `atlasHref` refuses it. */
export function normalAtlasUrl(u: AtlasUrl): AtlasUrl {
  const asOf = text(u.asOf);
  return {
    ...u,
    path: [...u.path],
    node: text(u.node),
    hide: list(u.hide),
    hideEdges: list(u.hideEdges),
    hideStates: list(u.hideStates),
    only: text(u.only),
    asOf,
    diff: u.diff && asOf !== null,
    effects: list(u.effects.filter((v) => v !== "").map(normalSigned)),
    impl: list(u.impl.filter((v) => v !== "").map(normalSigned)),
    row: text(u.row),
    col: text(u.col),
    q: text(u.q),
    project: text(u.project),
    org: text(u.org),
  };
}

const keys = Object.keys(defaultAtlasUrl()) as (keyof AtlasUrl)[];
export const sameAtlasUrl = (a: AtlasUrl, b: AtlasUrl): boolean =>
  keys.every((k) => {
    const [x, y] = [a[k], b[k]] as [unknown, unknown];
    return Array.isArray(x) && Array.isArray(y) ? x.length === y.length && x.every((v, i) => v === y[i]) : x === y;
  });

/** The address of a state only when a reload reads it back, else null. */
export function atlasHref(u: AtlasUrl): string | null {
  const href = formatAtlasUrl(u);
  return sameAtlasUrl(readAtlasHref(href), normalAtlasUrl(u)) ? href : null;
}

/** Whether a control's write would be taken: a control whose write would be refused is disabled, or says why. */
export const canWrite = (next: AtlasUrl | null): next is AtlasUrl => next !== null && atlasHref(next) !== null;

/** Whether a view's write would be taken (as `canWrite`, for a `ViewWrite`): what is selected besides never makes an address unwritable
 * that the view's own keys do not. */
export const canWriteView = (w: ViewWrite | null): w is ViewWrite => w !== null && atlasHref(writeAlone(w)) !== null;

export interface AtlasWrite {
  url: AtlasUrl;
  href: string;
  refused: boolean;
}

/** Under a test runner a refused write throws: a view that asks for one is a defect, and its test says so. */
const underTest = (): boolean => (globalThis as { process?: { env?: Record<string, string | undefined> } }).process?.env?.VITEST !== undefined;

/**
 * Every view and frame write ends here. A write that would not read back throws under a test runner; in production it is
 * logged and ignored.
 */
export function writeAtlasUrl(current: AtlasUrl, next: AtlasUrl, strict: boolean = underTest()): AtlasWrite {
  const href = atlasHref(next);
  if (href !== null) return { url: next, href, refused: false };
  const said = `atlas: a write refused - ${formatAtlasUrl(next)} does not read back as the state it was written from`;
  if (strict) throw new RangeError(said);
  console.error(said);
  return { url: current, href: formatAtlasUrl(current), refused: true };
}

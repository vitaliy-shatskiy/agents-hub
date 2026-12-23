import fc from "fast-check";
import { describe, expect, it } from "vitest";
import { carriable, defaultAtlasUrl, formatAtlasUrl, parseAtlasUrl, signedItem, signedWord, type AtlasUrl, type C4Level } from "./url";
import { atlasViewIds, type AtlasViewId } from "./views";
import { atlasHref, normalAtlasUrl, readAtlasHref, sameAtlasUrl, writeAtlasUrl } from "./write";

// `pnpm test` runs 300 per property, `pnpm --dir web properties` 1,000.
const RUNS = Number(process.env.LAYOUT_PROPERTY_RUNS ?? 300);

/** What a key is made of: plain letters, every character an address gives a meaning, encoded-looking text, dots, other scripts. */
const bits = ["a", "Z", "0", " ", "/", "%", "&", "=", "?", "#", "+", ":", ",", "@", "'", '"', "\\", ".", "..", "-", "~", "|", ";", "%2F", "%2e", "%00", "é", "日本", "😀", "\n", "\t", "<", ">", "{", "}", "[", "]", "^", "`"];
const join = (x: string[]) => x.join("");
const key = fc.array(fc.constantFrom(...bits), { minLength: 1, maxLength: 6 }).map(join);
const seg = key.filter(carriable);
const token = fc.constantFrom("agent", "file", "in-code", "a1", "claude-md", "x");
const signed = fc.tuple(fc.boolean(), token).map(([minus, t]) => (minus ? `-${t}` : t));
/** A word of a list key: a plain token, or any text - a capital, a space, a comma, a percent sign, another script. */
const word = fc.oneof(token, key);
/** A word that itself starts with a dash, or with the percent sign the dash is kept under. */
const dashWord = fc.tuple(fc.constantFrom("-", "--", "%2D", "%25", "%"), fc.oneof(token, key)).map(([lead, k]) => `${lead}${k}`);
/** An item of a signed list: the one form (`signedItem`) of any word - a dash word among them - and any text at all, as a hand writes it. */
const signedAny = fc.oneof(
  signed,
  fc.tuple(fc.boolean(), key).map(([minus, k]) => (minus ? `-${k}` : k)),
  fc.tuple(fc.boolean(), fc.oneof(word, dashWord)).map(([minus, w]) => signedItem(w, minus)),
);
const instant = fc.constantFrom("2026-10-09T12:00:00Z", "2026-10-09T12:00:00.250+03:00", "2024-02-29T23:59:59-11:30");
const zoom = fc.constantFrom("far" as const, "middle" as const, "near" as const);
const overlay = fc.constantFrom(null, "commits" as const, "tasks" as const);
const opt = <T>(a: fc.Arbitrary<T>) => fc.option(a, { nil: null });
const deepOf: Record<C4Level, number> = { context: 0, container: 0, component: 2, code: 3 };

const pathOf = (view: AtlasViewId | null): fc.Arbitrary<string[]> => {
  switch (view) {
    case "project":
      return fc.oneof(
        fc.constant<string[]>([]),
        seg.map((k) => [k]),
        fc.tuple(seg, fc.constantFrom<C4Level>("context", "container", "component", "code"), fc.array(seg, { maxLength: 3 })).map(([k, l, deep]) => [k, l, ...deep.slice(0, deepOf[l])]),
      );
    case "data-model":
    case "dynamic":
      return fc.oneof(
        fc.constant<string[]>([]),
        seg.map((s) => [s]),
      );
    case "matrix":
      return fc.constantFrom<string[]>([], ["projects"], ["packages"]);
    default:
      return fc.constant<string[]>([]);
  }
};

/** A state a view can mean to write: every view (and the home), every key, keys of any text. */
const writable: fc.Arbitrary<AtlasUrl> = fc.constantFrom<AtlasViewId | null>(null, ...atlasViewIds, "project", "project").chain((view) =>
  fc.record({
    view: fc.constant(view),
    path: pathOf(view),
    node: opt(key),
    zoom,
    // a list item is any word of the server's
    hide: fc.array(fc.oneof(word, dashWord), { maxLength: 3 }),
    hideEdges: fc.array(fc.oneof(word, dashWord), { maxLength: 3 }),
    hideStates: fc.array(fc.oneof(word, dashWord), { maxLength: 3 }),
    only: opt(key),
    overlay,
    asOf: opt(instant),
    diff: fc.boolean(),
    effects: fc.array(signedAny, { maxLength: 3 }),
    impl: fc.array(signedAny, { maxLength: 3 }),
    row: opt(key),
    col: opt(key),
    step: opt(fc.integer({ min: 1, max: 999_999 })),
    steps: opt(fc.integer({ min: 1, max: 999_999 })),
    q: opt(key),
    project: opt(key),
    org: opt(key),
  }),
);

/** Any text: the keys' pieces, nothing at all, halves of a surrogate pair. */
const anyText = fc.array(fc.constantFrom(...bits, "", "\uD800", "\uDC00", "a\uD83D"), { maxLength: 4 }).map(join);
const anyNumber = fc.oneof(fc.integer({ min: -5, max: 2_000_000 }), fc.constantFrom(0, 0.5, Number.NaN));
/** Any value of the type, and some outside it: a state no address can hold among them. */
const garbage: fc.Arbitrary<AtlasUrl> = fc.record({
  view: fc.constantFrom<AtlasViewId | null>(null, ...atlasViewIds),
  path: fc.array(fc.oneof(anyText, fc.constantFrom("context", "container", "component", "code", "projects", "packages")), { maxLength: 6 }),
  node: opt(anyText),
  zoom: fc.oneof(zoom, fc.constant("mid" as "far")),
  hide: fc.array(fc.oneof(token, anyText), { maxLength: 3 }),
  hideEdges: fc.array(fc.oneof(token, anyText), { maxLength: 3 }),
  hideStates: fc.array(fc.oneof(token, anyText), { maxLength: 3 }),
  only: opt(anyText),
  overlay,
  asOf: opt(fc.oneof(instant, anyText, fc.constant("2026-02-30T00:00:00Z"))),
  diff: fc.boolean(),
  effects: fc.array(fc.oneof(signed, anyText), { maxLength: 3 }),
  impl: fc.array(fc.oneof(signed, anyText), { maxLength: 3 }),
  row: opt(anyText),
  col: opt(anyText),
  step: opt(anyNumber),
  steps: opt(anyNumber),
  q: opt(anyText),
  project: opt(anyText),
  org: opt(anyText),
});

const urlKeys = Object.keys(defaultAtlasUrl()) as (keyof AtlasUrl)[];
/** Any state: all of it garbage, or a writable one with up to three keys spoiled (so a state is refused for one key at a time too). */
const anything: fc.Arbitrary<AtlasUrl> = fc.oneof(
  garbage,
  fc.tuple(writable, garbage, fc.array(fc.constantFrom(...urlKeys), { maxLength: 3 })).map(([good, bad, spoil]) => ({ ...good, ...Object.fromEntries(spoil.map((k) => [k, bad[k]])) })),
);

/** An address as a browser hands it on after its own URL parser (it resolves dot segments and re-encodes). */
const throughBrowser = (href: string): AtlasUrl => {
  const b = new URL(href, "http://hub.test");
  return parseAtlasUrl(b.pathname, b.search);
};

describe("the Atlas address round-trips", () => {
  it("every state a view can mean to write is taken, and reads back as itself - from the address and from a browser's parse of it", () => {
    let withPath = 0;
    fc.assert(
      fc.property(writable, (u) => {
        const href = atlasHref(u);
        expect(href, formatAtlasUrl(u)).not.toBeNull();
        const back = readAtlasHref(href as string);
        expect(back).toEqual(normalAtlasUrl(u));
        expect(formatAtlasUrl(back)).toBe(href);
        expect(throughBrowser(href as string)).toEqual(normalAtlasUrl(u));
        expect(writeAtlasUrl(defaultAtlasUrl(), u).url).toBe(u);
        if (u.path.length > 1) withPath++;
      }),
      { numRuns: RUNS },
    );
    // the generator reaches the deep paths, not only the flat views
    expect(withPath).toBeGreaterThan(0);
  });

  it("any state at all: writing never throws, what an address reads is written back the same, and a state the writer takes survives the reload", () => {
    let refused = 0;
    let taken = 0;
    fc.assert(
      fc.property(anything, (u) => {
        const read = readAtlasHref(formatAtlasUrl(u));
        // parse never returns a state the writer would write differently
        const again = atlasHref(read);
        expect(again).not.toBeNull();
        expect(readAtlasHref(again as string)).toEqual(read);
        expect(formatAtlasUrl(readAtlasHref(again as string))).toBe(again);

        const href = atlasHref(u);
        const current = defaultAtlasUrl();
        if (href === null) {
          refused++;
          expect(() => writeAtlasUrl(current, u, true)).toThrow(RangeError);
          expect(writeAtlasUrl(current, u, false)).toMatchObject({ url: current, refused: true, href: "/atlas" });
        } else {
          taken++;
          expect(sameAtlasUrl(readAtlasHref(href), normalAtlasUrl(u))).toBe(true);
          expect(throughBrowser(href)).toEqual(normalAtlasUrl(u));
        }
        // an empty or dot segment is never written, in any view; the home takes no path
        if (u.path.some((s) => !carriable(s)) || (u.view === null && u.path.length > 0)) expect(href).toBeNull();
      }),
      { numRuns: RUNS },
    );
    expect(refused).toBeGreaterThan(RUNS / 10);
    expect(taken).toBeGreaterThan(0);
  });

  it("any address text: reading never throws, and what is read is a state the writer takes", () => {
    const pathBit = fc.constantFrom("project", "matrix", "dynamic", "data-model", "landscape", "hooks", "decisions", "deployment", "a", "x y", "context", "component", "code", "packages", "%2F", "%E0%A4%A", "%", "..", ".", "", "%2e%2e");
    const queryKey = fc.constantFrom("node", "table", "hook", "zoom", "hide", "hideEdges", "hideStates", "only", "overlay", "asof", "diff", "effects", "impl", "row", "col", "step", "steps", "q", "project", "org", "nope");
    const queryValue = fc.oneof(fc.constantFrom("far", "mid", "1", "0", "20", "-3", "commits", "2026-10-09T12:00:00Z", "a,b", "-a", "A B", "", "%", "%2F", "+"), key.map(encodeURIComponent));
    fc.assert(
      fc.property(fc.array(pathBit, { maxLength: 7 }), fc.array(fc.tuple(queryKey, queryValue), { maxLength: 8 }), (path, query) => {
        const read = parseAtlasUrl(`/atlas/${path.join("/")}`, query.length === 0 ? "" : `?${query.map(([k, v]) => `${k}=${v}`).join("&")}`);
        const href = atlasHref(read);
        expect(href).not.toBeNull();
        expect(readAtlasHref(href as string)).toEqual(read);
      }),
      { numRuns: RUNS },
    );
  });

  it("Dash: in a signed list a word and its sign read back as they were written, whatever the word starts with; the only bare dash that opens an item of the address is the sign", () => {
    let dashes = 0;
    fc.assert(
      fc.property(fc.array(fc.tuple(fc.boolean(), fc.oneof(token, key, dashWord)), { maxLength: 4 }), (pairs) => {
        const u = { ...defaultAtlasUrl("hooks"), effects: pairs.map(([hidden, w]) => signedItem(w, hidden)), impl: pairs.map(([hidden, w]) => signedItem(w, !hidden)), hide: pairs.map(([, w]) => w) };
        const href = atlasHref(u);
        expect(href).not.toBeNull();
        const back = readAtlasHref(href as string);
        const said = (xs: { hidden: boolean; word: string }[]) => [...new Set(xs.map((x) => JSON.stringify([x.hidden, x.word])))].sort();
        expect(said(back.effects.map(signedWord))).toEqual(said(pairs.map(([hidden, word]) => ({ hidden, word }))));
        expect(said(back.impl.map(signedWord))).toEqual(said(pairs.map(([hidden, word]) => ({ hidden: !hidden, word }))));
        expect([...back.hide].sort()).toEqual([...new Set(pairs.map(([, w]) => w))].sort());
        const raw = (key: string) => new RegExp(`[?&]${key}=([^&]*)`).exec(href as string)?.[1]?.split(",") ?? [];
        expect(raw("effects").filter((x) => x.startsWith("-")).length).toBe(new Set(pairs.filter(([hidden]) => hidden).map(([, w]) => w)).size);
        expect(raw("hide").filter((x) => x.startsWith("-"))).toEqual([]);
        if (pairs.some(([, w]) => w.startsWith("-"))) dashes++;
      }),
      { numRuns: RUNS },
    );
    expect(dashes).toBeGreaterThan(0);
  });
});

/** Cases and layouts made once per file and shared frozen. */

/** Freezes `v` and everything it reaches: a test or a layout stage that writes to a shared case or layout throws instead. */
export function deepFreeze<T>(v: T): T {
  if (typeof v !== "object" || v === null || Object.isFrozen(v)) return v;
  Object.freeze(v);
  for (const x of Object.values(v)) deepFreeze(x);
  return v;
}

/**
 * The same case object for the same generated parameters, and its layout made once: fast-check draws the same
 * parameters from one seed in `fc.sample` and `fc.assert`, so the tests of a file lay each case out once. A shrunk
 * case is new parameters, made and laid out afresh. Cases and layouts are frozen.
 */
export function sharedCases<P, C extends object, L>(make: (p: P) => C, lay: (c: C) => L): { toCase: (p: P) => C; layoutOf: (c: C) => L } {
  const cases = new Map<string, C>();
  const layouts = new WeakMap<C, L>();
  return {
    toCase: (p) => {
      const key = JSON.stringify(p);
      let c = cases.get(key);
      if (c === undefined) cases.set(key, (c = deepFreeze(make(p))));
      return c;
    },
    layoutOf: (c) => {
      let l = layouts.get(c);
      if (l === undefined) layouts.set(c, (l = deepFreeze(lay(c))));
      return l;
    },
  };
}

import { en } from "./en";

/** `{name, plural, one {...} other {...}}`: the form the English plural rule picks for the number in `name`; `#` in the
 * form is that number. The forms hold no braces. */
const pluralBlock = /\{(\w+), plural, one \{([^{}]*)\} other \{([^{}]*)\}\}/g;
const rules = new Intl.PluralRules("en");

/** The catalogue string for `key` with each `{name}` filled from `vars` and each plural block resolved by its count; a
 * missing variable throws. */
export function t(key: keyof typeof en, vars?: Record<string, string | number>): string {
  const value = (name: string) => {
    const v = vars?.[name];
    if (v === undefined) throw new Error(`t("${key}"): no value for {${name}}`);
    return v;
  };
  return en[key]
    .replace(pluralBlock, (_, name: string, one: string, other: string) => {
      const v = value(name);
      return (rules.select(Number(v)) === "one" ? one : other).replace(/#/g, String(v));
    })
    .replace(/\{(\w+)\}/g, (_, name: string) => String(value(name)));
}

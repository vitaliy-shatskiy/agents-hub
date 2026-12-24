import { readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";
import { describe, expect, it } from "vitest";
import icons from "virtual:ah-icons";
import { iconNames as setNames, type IconName } from "@agentshub/core/icons";
import { atlasFace } from "@agentshub/core/atlas/views";
import type { Chip } from "./ui/Chip";
import type { NodeFace } from "./ui/diagram/Diagram";
import type { EmptyState } from "./ui/EmptyState";
import type { Icon } from "./ui/ui";

// `IconName` is the union generated from the icon data, so an unknown name fails `tsc`. Each constant below stops
// `tsc --noEmit` when its rule breaks.
type Same<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;
export const theIconTakesANameOfTheSet: Same<Parameters<typeof Icon>[0]["name"], IconName> = true;
export const aChipTakesANameOfTheSet: Same<NonNullable<Parameters<typeof Chip>[0]["icon"]>, IconName | false> = true;
export const anEmptyStateTakesANameOfTheSet: Same<NonNullable<Parameters<typeof EmptyState>[0]["icon"]>, IconName> = true;
export const aNodeFaceTakesANameOfTheSet: Same<NodeFace["icon"], IconName> = true;
export const aCoreDerivationCarriesANameOfTheSet: Same<ReturnType<typeof atlasFace>["icon"], IconName> = true;
export const anUnknownNameIsNone: Same<"no-such-icon" extends IconName ? true : false, false> = true;

// An unknown name draws an empty svg silently. The set is data of a virtual module, not a type, so the names used are
// collected from the sources.
const web = import.meta.dirname;
const core = join(web, "..", "..", "..", "packages", "core", "src");

function sources(dir: string, top: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = join(dir, e.name);
    if (e.isDirectory()) return (e.name === "design" && dir === top) || e.name === "__generated__" || e.name === "testing" ? [] : sources(p, top);
    return /\.tsx?$/.test(e.name) && !/\.(test|d)\.tsx?$/.test(e.name) ? [p] : [];
  });
}

const quoted = /(?<![=!]==\s*)["']([a-z][a-z0-9-]*)["']/g;
const namesIn = (expr: string) => [...expr.matchAll(quoted)].map((m) => m[1] as string);
/** The quoted names after a colon: a table's values (its keys may be quoted too). */
const valuesIn = (body: string) => [...body.matchAll(/:\s*["']([a-z][a-z0-9-]*)["']/g)].map((m) => m[1] as string);
const one = String.raw`["'][a-z0-9-]*["']`;
const forms: readonly [RegExp, (expr: string) => string[]][] = [
  // the value of an `icon` (or `...Icon`) attribute, key or type, as far as it goes: icon={c ? "x" : "y"} - the braces; a type
  // "x" | "y" - the union; icon="x" - the one name; icon: c ? "x" : "y", - up to the comma
  [new RegExp(String.raw`\b\w*[iI]con\??\s*[:=]\s*(?:\{([^}\n]*)\}|((?:${one}\s*\|\s*)+${one})|(${one})|([^,;\n]*))`, "g"), namesIn],
  // <Icon name="x" />, <Icon name={c ? "x" : "y"} />
  [new RegExp(String.raw`<Icon\b[^>]*?\bname=(?:\{([^}\n]*)\}|(${one}))`, "g"), namesIn],
  // const toneIcon: Record<Tone, string> = { neutral: "x", ... };  const icons = { ... } as const;
  [/\bconst\s+\w*[iI]cons?\b[^=;]*=\s*\{([^;]*?)\}\s*(?:as const)?;/g, valuesIn],
];
export function iconNames(file: string, text: string): [string, string][] {
  const out: [string, string][] = [];
  for (const [form, read] of forms)
    for (const m of text.matchAll(form)) {
      const line = text.slice(0, m.index).split("\n").length;
      for (const name of read(m.slice(1).find((g) => g !== undefined) ?? "")) out.push([name, `${file}:${line}`]);
    }
  return out;
}

describe("every icon name is a name of the design system's icon set", () => {
  it("the checked-in union of icon names equals the icon data (regenerate: node web/scripts/icon-names.mjs --write)", () => {
    expect([...setNames]).toEqual(Object.keys(icons).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0)));
    expect(new Set(setNames).size).toBe(setNames.length);
    expect([theIconTakesANameOfTheSet, aChipTakesANameOfTheSet, anEmptyStateTakesANameOfTheSet, aNodeFaceTakesANameOfTheSet, aCoreDerivationCarriesANameOfTheSet, anUnknownNameIsNone]).toEqual([true, true, true, true, true, true]);
  });

  it("the scan reads each form a name is written in", () => {
    const text = [
      '<Icon name="link" />',
      '<Icon name={out ? "arrow-right" : "arrow-left"} size={12} />',
      '<EmptyState icon="table" title={x}>',
      '<Chip icon={kind === "tests" ? "unrelated" : "link"}>',
      'const look = { direct: { icon: "checkmark" }, cycle: { icon: "update", tone: "error" } };',
      'flagIcon?: "disconnected" | "warning" | "time";',
      'const toneIcon: Record<Tone, string> = { neutral: "unrelated", info: "info-filled",\n  error: "exception" };',
    ].join("\n");
    expect(
      iconNames("x", text)
        .map(([n]) => n)
        .sort(),
    ).toEqual(["arrow-left", "arrow-right", "checkmark", "disconnected", "exception", "info-filled", "link", "link", "table", "time", "unrelated", "unrelated", "update", "warning"].sort());
    expect(Object.keys(icons).length).toBeGreaterThan(100);
    expect("link" in icons && !("no-such-icon" in icons)).toBe(true);
  });

  it("apps/web/src and packages/core/src name no icon the set does not hold", () => {
    const found = [...sources(web, web).map((f) => [f, relative(web, f)] as const), ...sources(core, core).map((f) => [f, `core/${relative(core, f)}`] as const)].flatMap(([f, name]) =>
      iconNames(name.replace(/\\/g, "/"), readFileSync(f, "utf8")),
    );
    expect(new Set(found.map(([n]) => n)).size).toBeGreaterThan(40);
    for (const used of ["checkmark", "update", "warning", "project", "link"])
      expect(
        found.some(([n]) => n === used),
        used,
      ).toBe(true);
    expect(found.filter(([n]) => !(n in icons)).map(([n, at]) => `${n} (${at})`)).toEqual([]);
  });
});

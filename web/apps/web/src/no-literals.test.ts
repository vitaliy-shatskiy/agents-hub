import { readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";
import { describe, expect, it } from "vitest";

const notVar = String.raw`(?!\s*["'\x60]?var\(--)`;
const rules = [
  /#[0-9a-fA-F]{3,8}\b/,
  /\b(rgba?|hsla?|oklch|oklab|lab|lch|hwb)\(/,
  new RegExp(String.raw`font-(family|size)\s*:${notVar}`),
  new RegExp(String.raw`(^|[\s;{,])font\s*:${notVar}`),
  new RegExp(String.raw`\bfont(Family|Size)\s*:${notVar}`),
  /\b(text|leading)-\[[\d.]+(px|r?em|pt)\]/,
  /\bfont-\[/,
];

function literalHits(name: string, text: string): string[] {
  return text.split(/\r?\n/).flatMap((line, i) => (rules.some((r) => r.test(line)) ? [`${name}:${i + 1}`] : []));
}

function sources(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = join(dir, e.name);
    if (e.isDirectory()) return e.name === "design" && dir === src ? [] : sources(p);
    return /\.(ts|tsx|css)$/.test(e.name) && p !== self ? [p] : [];
  });
}

const src = import.meta.dirname;
const self = join(src, "no-literals.test.ts");

describe("no token literals", () => {
  it("flags every literal form, one per line", () => {
    const hits = [
      "color: " + "#1e1f22;",
      "background: rgb(1 2 3);",
      "border-color: hsl(0 0% 50%);",
      "font-" + "family: Segoe UI;",
      "font-" + "size: 12px;",
      "font-" + "size: 12.5px;",
      "  font: 12px/16px Segoe UI;",
      "style={{ fontSize: 12 }}",
      "style={{ fontFamily: 'Segoe UI' }}",
      // Split so Tailwind's scanner does not build these classes into the app's CSS.
      'className="text-' + '[12px]"',
      'className="font-' + "['Segoe_UI']\"",
    ];
    expect(literalHits("x", hits.join("\n"))).toHaveLength(hits.length);
  });

  it("allows tokens and unrelated px", () => {
    const ok = ["font-" + "family: var(--font-sans);", "font: var(--type-body);", 'style={{ fontFamily: "var(--font-mono)", padding: 4 }}', "padding: 4px;", 'className="text-' + "sm type-" + 'body"'];
    expect(literalHits("x", ok.join("\n"))).toEqual([]);
  });

  it("apps/web/src outside src/design holds none", () => {
    const files = sources(src);
    expect(files.map((f) => relative(src, f))).toContain("main.tsx");
    expect(files.flatMap((f) => literalHits(relative(src, f), readFileSync(f, "utf8")))).toEqual([]);
  });
});

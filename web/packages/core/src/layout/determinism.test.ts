import { mkdtempSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const here = fileURLToPath(new URL(".", import.meta.url));
const FORBIDDEN = /Math\.random|\bDate\b|\bperformance\b|\bcrypto\b|localeCompare|\bIntl\b|\bdocument\b|\bwindow\b|\bnavigator\b|\bglobalThis\b/;

/** The engine's non-test files: under layout/, not testing/. */
const engineFiles = () =>
  readdirSync(here)
    .filter((f) => f.endsWith(".ts") && !f.endsWith(".test.ts"))
    .map((f) => join(here, f));
/** Drops line and block comments; string and template literals are kept whole, so a `//` inside one cuts nothing. */
function stripComments(s: string): string {
  let out = "";
  let i = 0;
  while (i < s.length) {
    const c = s[i] as string;
    const n = s[i + 1];
    if (c === "/" && n === "/") {
      while (i < s.length && s[i] !== "\n") i++;
    } else if (c === "/" && n === "*") {
      const end = s.indexOf("*/", i + 2);
      i = end < 0 ? s.length : end + 2;
    } else if (c === '"' || c === "'" || c === "`") {
      let j = i + 1;
      while (j < s.length && s[j] !== c) j += s[j] === "\\" ? 2 : 1;
      out += s.slice(i, j + 1);
      i = j + 1;
    } else {
      out += c;
      i++;
    }
  }
  return out;
}

describe("determinism scan", () => {
  it("scans the engine files", () =>
    expect(
      engineFiles()
        .map((f) => f.slice(here.length))
        .sort(),
    ).toContain("order.ts"));

  it("no clock, randomness, locale or DOM name in the engine", () => {
    for (const f of engineFiles()) expect(stripComments(readFileSync(f, "utf8")), f).not.toMatch(FORBIDDEN);
  });

  it("the scan can fail: a copy of order.ts with Math.random() matches", () => {
    const tmp = mkdtempSync(join(tmpdir(), "layout-scan-"));
    const f = join(tmp, "order.ts");
    writeFileSync(f, `${readFileSync(join(here, "order.ts"), "utf8")}\nexport const noise = () => Math.random();\n`);
    expect(stripComments(readFileSync(f, "utf8"))).toMatch(FORBIDDEN);
  });

  it("a forbidden name in a comment only is not refused", () => expect(stripComments("const a = 1; // Date.now()\n/* window */")).not.toMatch(FORBIDDEN));

  it("a // inside a string does not hide the rest of its line", () => {
    expect(stripComments('const u = "http://x"; const r = Math.random();')).toMatch(FORBIDDEN);
    expect(stripComments("const u = `a//b`; Date.now();")).toMatch(FORBIDDEN);
    expect(stripComments("const q = 'it\\'s //'; navigator.x;")).toMatch(FORBIDDEN);
  });
});

import { readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";
import { describe, expect, it } from "vitest";

/** Every form field carries a `name` or an `id` written on the tag (a spread proves neither): the browser reports
 * one without as an issue. */
const root = join(__dirname, "..");

function files(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = join(dir, e.name);
    if (e.isDirectory()) return e.name === "node_modules" || e.name === "__generated__" ? [] : files(p);
    return /\.tsx$/.test(e.name) && !/\.test\.tsx$/.test(e.name) ? [p] : [];
  });
}

function attrsAt(text: string, at: number): string {
  let depth = 0;
  let quote = "";
  for (let i = at; i < text.length; i++) {
    const c = text[i];
    if (quote) {
      if (c === quote) quote = "";
    } else if (c === '"' || c === "'" || c === "`") quote = c;
    else if (c === "{") depth++;
    else if (c === "}") depth--;
    else if (c === ">" && depth === 0) return text.slice(at, i);
  }
  return text.slice(at);
}

describe("form fields", () => {
  it("every input, select and textarea has a name or an id", () => {
    const bare: string[] = [];
    for (const f of files(root)) {
      const text = readFileSync(f, "utf8");
      for (const m of text.matchAll(/<(input|select|textarea)\b/g)) {
        const attrs = attrsAt(text, (m.index ?? 0) + m[0].length);
        if (!/(^|\s)(name|id)=/.test(attrs)) bare.push(`${relative(root, f)}:${text.slice(0, m.index).split("\n").length} ${m[1]}`);
      }
    }
    expect(bare).toEqual([]);
  });
});

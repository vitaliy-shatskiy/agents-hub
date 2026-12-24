import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";

/** Without the icon link the browser asks for /favicon.ico, which the site does not serve: every page logs a 404. */
const app = join(__dirname, "..");

describe("app icon", () => {
  it("index.html links an icon that public/ holds", () => {
    const html = readFileSync(join(app, "index.html"), "utf8");
    const href = /<link\s+rel="icon"[^>]*\shref="\/([^"]+)"/.exec(html)?.[1];
    expect(href).toBeDefined();
    expect(existsSync(join(app, "public", href as string))).toBe(true);
  });
});

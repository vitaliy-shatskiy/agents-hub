// Typed wrapper of layout-assert.devtools.js, which the specs evaluate as text.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import type { Page } from "@playwright/test";

export const layoutProblemsSource = readFileSync(join(import.meta.dirname, "layout-assert.devtools.js"), "utf8");

export const layoutProblemsCall = `(() => {\n${layoutProblemsSource}\nreturn layoutProblems();\n})()`;

export async function layoutProblems(page: Page): Promise<string[]> {
  return await page.evaluate<string[]>(layoutProblemsCall);
}

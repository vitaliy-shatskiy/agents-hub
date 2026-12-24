import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { expect } from "vitest";

const dir = fileURLToPath(new URL("../__golden__/", import.meta.url));

/** Compares `JSON.stringify(value, null, 1)` with `__golden__/<name>.json`; `UPDATE_GOLDEN=1` writes it (and the SVG beside it). */
export function expectGolden(name: string, value: unknown, svg?: string): void {
  const json = `${JSON.stringify(value, null, 1)}\n`;
  const file = `${dir}${name}.json`;
  if (process.env.UPDATE_GOLDEN === "1") {
    mkdirSync(dir, { recursive: true });
    writeFileSync(file, json);
    if (svg !== undefined) writeFileSync(`${dir}${name}.svg`, svg);
    return;
  }
  expect(existsSync(file), `golden ${name} is missing: run with UPDATE_GOLDEN=1`).toBe(true);
  expect(json).toBe(readFileSync(file, "utf8").replace(/\r\n/g, "\n"));
}

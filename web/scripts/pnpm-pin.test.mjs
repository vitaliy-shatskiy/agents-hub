import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { expect, it } from "vitest";

const web = resolve(import.meta.dirname, "..");
const pin = (dir) => JSON.parse(readFileSync(resolve(dir, "package.json"), "utf8")).packageManager;

// corepack takes the pin of the directory it starts in: without the root's, `pnpm --dir web` runs corepack's default pnpm and is refused
it("the repository root and web pin the same pnpm", () => {
  expect(pin(web)).toMatch(/^pnpm@\d+\.\d+\.\d+/);
  expect(pin(resolve(web, ".."))).toBe(pin(web));
});

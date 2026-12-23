import { spawnSync } from "node:child_process";
import { cpSync, existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { afterAll, beforeAll, describe, expect, it } from "vitest";

const script = resolve(import.meta.dirname, "sync-design.mjs");
const repo = resolve(import.meta.dirname, "../..");
let root;
const run = (...args) => spawnSync(process.execPath, [script, ...args, "--root", root], { encoding: "utf8" });
const design = (...p) => join(root, "web/apps/web/src/design", ...p);
const source = (...p) => join(root, "web/design-system", ...p);

beforeAll(() => {
  root = mkdtempSync(join(tmpdir(), "sync-design-"));
  cpSync(join(repo, "web/design-system"), source(), { recursive: true });
  expect(run().status).toBe(0);
});
afterAll(() => rmSync(root, { recursive: true, force: true }));

describe("sync-design", () => {
  it("copies the four kinds of file and writes the lock", () => {
    for (const f of ["tokens.css", "tailwind.theme.css", "bundle.css", "bundle.js", "fonts/JetBrainsMono-Regular.woff2"]) expect(existsSync(design(f)), f).toBe(true);
    const lock = JSON.parse(readFileSync(join(root, "web/design.lock.json"), "utf8"));
    expect(lock["web/design-system/components/bundle.css"]).toMatch(/^[0-9a-f]{64}$/);
    expect(run("--check").status).toBe(0);
  });

  it("--check exits 1 when one byte of a copy changes, 0 once restored", () => {
    const file = design("tokens.css");
    const original = readFileSync(file);
    const changed = Buffer.from(original);
    changed[0] ^= 1;
    writeFileSync(file, changed);
    const res = run("--check");
    expect(res.status).toBe(1);
    expect(res.stderr).toContain("tokens.css");
    writeFileSync(file, original);
    expect(run("--check").status).toBe(0);
  });

  it("--check exits 1 when a copy is missing or an extra file sits in the copy", () => {
    const font = design("fonts/JetBrainsMono-Bold.woff2");
    const bytes = readFileSync(font);
    rmSync(font);
    expect(run("--check").status).toBe(1);
    writeFileSync(font, bytes);
    writeFileSync(design("extra.css"), "");
    expect(run("--check").status).toBe(1);
    rmSync(design("extra.css"));
    expect(run("--check").status).toBe(0);
  });

  it("an edited design file without a sync: --check and --copy exit 1 until the sync rewrites the lock", () => {
    const file = source("tokens.css");
    const original = readFileSync(file);
    writeFileSync(file, Buffer.concat([original, Buffer.from("\n")]));
    expect(run("--check").status).toBe(1);
    expect(run("--copy").status).toBe(1);
    expect(run().status).toBe(0);
    expect(run("--check").status).toBe(0);
    writeFileSync(file, original);
    expect(run().status).toBe(0);
  });

  it("--copy restores an edited copy from the locked sources", () => {
    writeFileSync(design("bundle.css"), "edited");
    expect(run("--copy").status).toBe(0);
    expect(run("--check").status).toBe(0);
  });

  it("a fresh checkout without src/design: --check verifies the lock alone", () => {
    rmSync(design(), { recursive: true, force: true });
    expect(run("--check").status).toBe(0);
    const file = source("tokens.css");
    const original = readFileSync(file);
    writeFileSync(file, Buffer.concat([original, Buffer.from("\n")]));
    expect(run("--check").status).toBe(1);
    writeFileSync(file, original);
    expect(run("--copy").status).toBe(0);
    expect(run("--check").status).toBe(0);
  });

  it("any text file, not only CSS, hashes the same with CRLF and LF endings", () => {
    const lockFile = join(root, "web/design.lock.json");
    const licence = source("fonts/OFL.txt");
    writeFileSync(licence, "Copyright\r\nSIL Open Font License\r\n");
    expect(run().status).toBe(0);
    const crlf = readFileSync(lockFile, "utf8");
    writeFileSync(licence, "Copyright\nSIL Open Font License\n");
    expect(run().status).toBe(0);
    expect(readFileSync(lockFile, "utf8")).toBe(crlf);
    rmSync(licence);
    expect(run().status).toBe(0);
  });

  it("the lock does not depend on the checkout's line endings", () => {
    const lockFile = join(root, "web/design.lock.json");
    const before = readFileSync(lockFile, "utf8");
    const file = source("tokens.css");
    const original = readFileSync(file, "utf8");
    const flipped = original.includes("\r\n") ? original.replace(/\r\n/g, "\n") : original.replace(/\n/g, "\r\n");
    writeFileSync(file, flipped);
    expect(run().status).toBe(0);
    expect(readFileSync(lockFile, "utf8")).toBe(before);
    writeFileSync(file, original);
    expect(run().status).toBe(0);
  });

  it("reads web/design-system and never docs/design", () => {
    // a decoy export elsewhere with other bytes: a script reading it would copy the decoy and key the lock by it
    const decoy = join(root, "docs/design/system");
    cpSync(source(), decoy, { recursive: true });
    writeFileSync(join(decoy, "tokens.css"), "/* decoy */\n");
    try {
      expect(run().status).toBe(0);
      const keys = Object.keys(JSON.parse(readFileSync(join(root, "web/design.lock.json"), "utf8")));
      expect(keys.length).toBeGreaterThan(0);
      expect(keys.filter((k) => !k.startsWith("web/design-system/"))).toEqual([]);
      expect(readFileSync(design("tokens.css")).equals(readFileSync(source("tokens.css")))).toBe(true);
      expect(run("--check").status).toBe(0);
    } finally {
      rmSync(join(root, "docs"), { recursive: true, force: true });
    }
  });
});

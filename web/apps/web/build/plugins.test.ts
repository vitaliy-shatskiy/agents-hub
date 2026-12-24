import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ahIcons, persistedMap } from "./plugins";

const dirs: string[] = [];
const temp = () => {
  const d = mkdtempSync(join(tmpdir(), "web-build-"));
  dirs.push(d);
  return d;
};
afterEach(() => dirs.splice(0).forEach((d) => rmSync(d, { recursive: true, force: true })));

type Hook = (this: unknown, ...a: unknown[]) => unknown;
const hook = (h: unknown) => (typeof h === "function" ? h : (h as { handler: unknown }).handler) as Hook;

describe("persistedMap", () => {
  it("the build fails without the persisted map", () => {
    const file = join(temp(), "persisted-operations.json");
    const ctx = { emitFile: vi.fn() };
    expect(() => hook(persistedMap(file).generateBundle).call(ctx)).toThrow(/run pnpm relay/);
    expect(ctx.emitFile).not.toHaveBeenCalled();
  });

  it("emits the map into dist/ as persisted-operations.json", () => {
    const file = join(temp(), "persisted-operations.json");
    writeFileSync(file, '{"a":"query A { viewer { name } }"}');
    const ctx = { emitFile: vi.fn() };
    hook(persistedMap(file).generateBundle).call(ctx);
    expect(ctx.emitFile).toHaveBeenCalledWith(expect.objectContaining({ type: "asset", fileName: "persisted-operations.json" }));
  });
});

describe("ahIcons", () => {
  it("serves the icon data of the synced bundle.js as a module", () => {
    const bundle = join(temp(), "bundle.js");
    writeFileSync(bundle, '(function () {\n  var ICONS = {"leaf":{"12":["currentColor","<path/>"]}};\n})();\n');
    const p = ahIcons(bundle);
    const id = hook(p.resolveId)("virtual:ah-icons") as string;
    expect(id).toBeTruthy();
    expect(hook(p.load)(id)).toBe('export default {"leaf":{"12":["currentColor","<path/>"]}};');
  });

  it("fails when the bundle has no icon data, or is not synced", () => {
    const bundle = join(temp(), "bundle.js");
    writeFileSync(bundle, "var X = 1;\n");
    const p = ahIcons(bundle);
    const id = hook(p.resolveId)("virtual:ah-icons") as string;
    expect(() => hook(p.load)(id)).toThrow(/no icon data/);
    expect(() => hook(ahIcons(join(temp(), "missing.js")).load)(id)).toThrow(/pnpm sync-design/);
  });
});

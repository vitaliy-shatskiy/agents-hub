import { execFileSync } from "node:child_process";
import { writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { join } from "node:path";
import type { ConcreteRequest } from "relay-runtime";
import { beforeAll, describe, expect, it } from "vitest";

// relay-test/ holds a stub schema and one tagged query; the compiler writes its artifact there.
const fixture = join(import.meta.dirname, "../relay-test");

beforeAll(() => {
  writeFileSync(join(fixture, "persisted-operations.json"), "{}\n");
  execFileSync(process.execPath, [createRequire(import.meta.url).resolve("relay-compiler/cli.js")], { cwd: fixture, stdio: "pipe" });
}, 60_000);

describe("relay transform", () => {
  it("a graphql tag resolves to its generated artifact, persisted id and text", async () => {
    const { probe } = (await import("../relay-test/src/Probe")) as { probe: ConcreteRequest };
    expect(probe.kind).toBe("Request");
    expect(probe.params.name).toBe("ProbeQuery");
    expect(probe.params.id).toMatch(/^[0-9a-f]{64}$/);
    expect(probe.params.text).toContain("viewer");
  });
});

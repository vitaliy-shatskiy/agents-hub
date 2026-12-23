import { describe, expect, it } from "vitest";
import { layoutBands, type BandLayoutInput } from "../layout/bands";
import { t } from "../i18n/t";
import { deriveHooks, hookFiles, hookScope, relatedHooks } from "./hooks";
import { hooksSet } from "./testing/sets";
import { defaultAtlasUrl } from "./url";

const ctx = { viewport: { width: 1920, height: 1080 }, diff: null };

describe("deriveHooks", () => {
  it("a hook by its name alone, with no number, as the hooks of an event run together; the group title carries count and the longest budget", () => {
    const c = deriveHooks(hooksSet(), defaultAtlasUrl("hooks"), ctx);
    const input = c.input as BandLayoutInput;
    const name = (ref: string) => input.nodes.find((n) => n.id === ref)?.name;
    expect(name("hook:PreToolUse:git-guard")).toBe("git-guard");
    expect(name("hook:PreToolUse:kettle")).toBe("kettle");
    expect(name("hook:Stop:lint")).toBe("lint");
    // events in the order they occur, a band each; rules and scripts after
    expect(input.groups.map((g) => [g.id, g.band])).toEqual([
      ["event:SessionStart", 0],
      ["event:PreToolUse", 1],
      ["event:Stop", 2],
      ["kind:rule", 3],
      ["kind:script", 4],
    ]);
    expect(input.groups.find((g) => g.id === "event:PreToolUse")?.title).toBe("PreToolUse · 4 hooks · longest 1 s"); // "budget", in seconds from 1000 ms
    expect(input.groups.find((g) => g.id === "event:Stop")?.title).toBe(t("atlas.hooks.group.one", { event: "Stop", budget: "5 s" }));
    expect(input.wrap).toBe("fit");
    // no lines: every edge is quiet until a hook is selected
    const l = layoutBands(input);
    expect(l.counts.edges.held.quiet).toBe(l.counts.edges.total);
    expect(l.lines.filter((x) => !x.quiet)).toEqual([]);
  });

  it("selecting keeps the hooks that share a rule", () => {
    const set = hooksSet();
    expect([...relatedHooks(set, "hook:PreToolUse:git-guard")].sort()).toEqual(["hook:PreToolUse:git-guard", "hook:PreToolUse:kettle"]);
    expect([...relatedHooks(set, "hook:PreToolUse:steam")]).toEqual(["hook:PreToolUse:steam"]);
    expect([...relatedHooks(set, "hook:SessionStart:hello")]).toEqual(["hook:SessionStart:hello"]);
  });

  it("filters Effects and Implementation: -x hides x, a bare x keeps only x; the rows show what they hide", () => {
    const set = hooksSet();
    const c = deriveHooks(set, { ...defaultAtlasUrl("hooks"), effects: ["-context", "-observe"] }, ctx);
    const hooks = (c.input as BandLayoutInput).nodes
      .filter((n) => n.type === "hook")
      .map((n) => n.id)
      .sort();
    expect(hooks).toEqual(["hook:PreToolUse:git-guard", "hook:PreToolUse:kettle"]);
    expect(c.filters.effects).toEqual([
      { type: "deny", count: 2, checked: true },
      { type: "context", count: 3, checked: false },
      { type: "observe", count: 1, checked: false },
    ]);
    const host = deriveHooks(set, { ...defaultAtlasUrl("hooks"), impl: ["host"] }, ctx);
    expect((host.input as BandLayoutInput).nodes.filter((n) => n.type === "hook").map((n) => n.id)).toEqual(["hook:PreToolUse:steam"]);
    expect(host.filters.impl).toEqual([
      { type: "script", count: 5, checked: false },
      { type: "host", count: 1, checked: true },
    ]);
  });

  it("a hook whose source changed after the generation is flagged for the layout", () => {
    const base = hooksSet();
    const set = { ...base, nodes: base.nodes.map((n) => (n.ref === "hook:Stop:lint" ? { ...n, sourceChanged: { path: "settings.json", at: "2026-10-10T09:30:00Z" } } : n)) };
    const input = deriveHooks(set, defaultAtlasUrl("hooks"), ctx).input as BandLayoutInput;
    expect(input.nodes.find((n) => n.id === "hook:Stop:lint")!.flag).toBe(1);
    expect(input.nodes.find((n) => n.id === "hook:PreToolUse:kettle")!.flag).toBeUndefined();
  });
});

describe("where a hook is declared", () => {
  it("the scope is read from the file's path: user, project, local, plugin; any other file has none", () => {
    expect(hookScope("~/.claude/settings.json")).toBe("user");
    expect(hookScope("C:\\Users\\me\\.claude\\settings.json")).toBe("user");
    expect(hookScope(".claude/settings.json")).toBe("project");
    expect(hookScope(".claude/settings.local.json")).toBe("local");
    expect(hookScope("plugins/guard/hooks/hooks.json")).toBe("plugin");
    expect(hookScope("hooks.manifest.json")).toBeNull();
    expect(hookScope("my-settings.json")).toBeNull();
  });

  it("a hook's files are the sources of its hook rows, each once; a hook with no row falls back to its own source", () => {
    const hook = hooksSet().nodes.find((n) => n.kind === "hook")!;
    const row = (sourcePath: string, value: Record<string, unknown> | null) => ({ origin: "parser:settings-hooks", sourcePath, line: null, json: "", value });
    const two = {
      ...hook,
      attrRows: [row("~/.claude/settings.json", { event: "PreToolUse" }), row(".claude/settings.json", { event: "PreToolUse" }), row("~/.claude/settings.json", { event: "PreToolUse" }), row("commits.json", { lastCommitAt: "x" })],
    };
    expect(hookFiles(two)).toEqual(["~/.claude/settings.json", ".claude/settings.json"]);
    expect(hookFiles({ ...hook, attrRows: [], source: { path: "settings.json", line: 3 } })).toEqual(["settings.json"]);
    expect(hookFiles({ ...hook, attrRows: [], source: null })).toEqual([]);
  });
});

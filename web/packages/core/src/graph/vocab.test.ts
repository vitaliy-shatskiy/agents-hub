import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { atlasKindFace, edgeKindType, edgeOriginOf, edgeTypeKey, edgeTypeOf, edgeTypes, kindFaceOf, nodeFamily, nodeIcon, nodeKindType, nodeTypeKey, nodeTypeOf, nodeTypes } from "./vocab";

/** The constants of one C# kinds class (Domain/NodeKinds.cs, Domain/EdgeKinds.cs), in file order. */
function kindsOf(cls: "NodeKinds" | "EdgeKinds"): string[] {
  const src = readFileSync(join(import.meta.dirname, `../../../../../src/Modules/AgentsHub.Graph/Domain/${cls}.cs`), "utf8");
  const body = src.slice(src.indexOf(`class ${cls}`));
  return [...body.matchAll(/const string \w+ = "([a-z-]+)"/g)].map((m) => m[1] as string);
}

describe("vocab", () => {
  it("every constant of NodeKinds.cs and EdgeKinds.cs has an explicit entry", () => {
    const nodeKinds = kindsOf("NodeKinds");
    expect(nodeKinds).toHaveLength(39);
    expect(Object.keys(nodeKindType).sort()).toEqual([...nodeKinds].sort());
    const edgeKinds = kindsOf("EdgeKinds");
    expect(edgeKinds.length).toBeGreaterThanOrEqual(8);
    expect(Object.keys(edgeKindType).sort()).toEqual([...edgeKinds].sort());
  });

  it("the D157 table", () => {
    expect(nodeKindType).toEqual({
      task: "task",
      fact: "fact",
      card: "card",
      "card-ref": "missing",
      file: "doc",
      doc: "doc",
      decision: "doc",
      "session-summary": "doc",
      commit: "repo",
      repo: "repo",
      project: "project",
      "solution-project": "project",
      "test-project": "project",
      hook: "hook",
      "hook-verb": "hook",
      guard: "hook",
      skill: "skill",
      agent: "agent",
      model: "agent",
      rule: "rule",
      "claude-md": "rule",
      script: "script",
      tool: "script",
      config: "config",
      command: "script",
      "mcp-server": "mcp",
      rpc: "code",
      "cli-verb": "code",
      table: "code",
      package: "code",
      system: "code",
      container: "code",
      component: "code",
      scenario: "doc",
      service: "config",
      account: "config",
      directory: "config",
      endpoint: "config",
      "registry-key": "config",
    });
    expect(edgeKindType).toEqual({
      cites: "cites",
      "links-to": "links",
      references: "links",
      implements: "links",
      relates: "links",
      names: "mentions",
      holds: "part-of",
      runs: "runs",
      blocks: "blocks",
    });
    expect(nodeTypes.filter((t) => !Object.values(nodeKindType).includes(t))).toEqual(["worktree", "session"]);
    expect(edgeTypes.filter((t) => !Object.values(edgeKindType).includes(t))).toEqual(["touched-by"]);
  });

  it("unresolved -> missing", () => {
    expect(nodeTypeOf("card", true)).toBe("missing");
    expect(nodeTypeOf("file", true)).toBe("missing");
    expect(nodeTypeOf("card", false)).toBe("card");
    expect(nodeTypeOf("card-ref", false)).toBe("missing");
    expect(nodeTypeOf("no-such-kind", false)).toBe("missing");
    expect(nodeTypeOf("toString", false)).toBe("missing");
  });

  it("nodeTypes has 16 + missing in the README's order", () => {
    expect(nodeTypes).toEqual(["task", "fact", "card", "rule", "skill", "agent", "hook", "script", "config", "mcp", "project", "repo", "worktree", "session", "doc", "code", "missing"]);
    expect(edgeTypes).toEqual(["links", "mentions", "cites", "blocks", "runs", "part-of", "touched-by"]);
  });

  it("icons and families of the README; message keys", () => {
    expect(nodeTypes.map((t) => nodeIcon[t])).toEqual(["task", "bookmark", "article", "shield", "puzzle", "agents", "pipeline", "terminal", "parameters", "connected", "project", "vcs-root", "branches", "comment", "file", "code", "help"]);
    expect(nodeTypes.slice(0, 16).map((t) => nodeFamily[t])).toEqual([1, 5, 5, 2, 2, 2, 6, 6, 6, 6, 3, 3, 3, 7, 8, 4]);
    expect(nodeTypeKey("mcp")).toBe("graph.type.mcp");
    expect(edgeTypeKey("part-of")).toBe("graph.edge.part-of");
  });

  it("vocab: the nine kinds take D190's icons and families", () => {
    expect(atlasKindFace).toEqual({
      system: { icon: "group", family: 4 },
      container: { icon: "services", family: 4 },
      component: { icon: "curly-brackets", family: 4 },
      scenario: { icon: "activity", family: 8 },
      service: { icon: "services", family: 1 },
      account: { icon: "user", family: 7 },
      endpoint: { icon: "link", family: 6 },
      "registry-key": { icon: "parameters", family: 6 },
      directory: { icon: "folder", family: 8 },
    });
    expect(Object.keys(atlasKindFace).every((k) => Object.prototype.hasOwnProperty.call(nodeKindType, k))).toBe(true);
    expect(kindFaceOf("account", false)).toEqual({ icon: "user", family: 7 });
    expect(kindFaceOf("account", true)).toEqual({ icon: "help", family: 5 }); // unresolved: missing, whatever the kind
    expect(kindFaceOf("table", false)).toEqual({ icon: "code", family: 4 }); // a kind without its own face: its type's
  });

  it("an unknown edge kind reads as links; origins map to the label icon", () => {
    expect(edgeTypeOf("names")).toBe("mentions");
    expect(edgeTypeOf("no-such-kind")).toBe("links");
    expect(edgeTypeOf("constructor")).toBe("links");
    expect(edgeOriginOf("agent")).toBe("user");
    expect(edgeOriginOf("parser:task-links")).toBe("file");
    expect(edgeOriginOf("commit")).toBe("commit");
  });
});

import { describe, expect, it } from "vitest";
import { commitAttrs, componentAttrs, containerAttrs, decisionAttrs, deployAttrs, edgeRefs, hookAttrs, mergeAttrs, packageAttrs, projectAttrs, scenarioAttrs, tableAttrs } from "./attrs";
import { rawEdge, rawNode, row, setOf } from "./testing/build";

const bad = (field: string) => ({ ok: false, field });

describe("attributes", () => {
  it("two origins merge, the first by origin order wins, both kept for the inspector", () => {
    expect(mergeAttrs({ "parser:b": { x: 2, y: 2 }, "parser:a": { x: 1 }, "parser:z": { z: 3, x: 3 } }, ["parser:a", "parser:b"])).toEqual({ x: 1, y: 2, z: 3 });
    const set = setOf("hooks", [
      rawNode("hook:Stop:lint", {
        attrs: [row("parser:rules", '{"effect":"deny","order":9}', "rules.md"), row("parser:settings-hooks", '{"event":"Stop","order":1.0}', "settings.json")],
      }),
    ]);
    const n = set.nodes[0]!;
    expect(n.attrs).toEqual({ event: "Stop", order: 1, effect: "deny" });
    expect(n.byOrigin).toEqual({ "parser:rules": { effect: "deny", order: 9 }, "parser:settings-hooks": { event: "Stop", order: 1 } });
    expect(n.attrRows.map((r) => r.json)).toEqual(['{"effect":"deny","order":9}', '{"event":"Stop","order":1.0}']);
    const planned = setOf(
      "deployment",
      [rawNode("service:a", { attrs: [row("parser:deploy-script", { planned: true })] }), rawNode("account:b")],
      [rawEdge("1", "service:a", "references", "account:b", { attrs: '{"quiet":true,"access":"M"}' })],
    );
    expect(planned.nodes.map((x) => x.planned)).toEqual([true, false]);
    expect(planned.edges[0]).toMatchObject({ quiet: true, planned: false, attrs: { quiet: true, access: "M" }, attrsJson: '{"quiet":true,"access":"M"}' });
  });

  it("package overrides join across the rows of one origin (one row per project file), first by source path per project", () => {
    const set = setOf("matrix", [
      rawNode("package:Grpc", {
        attrs: [
          row(
            "parser:csproj",
            {
              overrides: [
                { project: "B", version: "1.4.0" },
                { project: "A", version: "9.9.9" },
              ],
            },
            "repo/B/B.csproj",
          ),
          row("parser:csproj", { version: "1.2.0" }, "Directory.Packages.props"),
          row("parser:csproj", { overrides: [{ project: "A", version: "1.3.0" }] }, "repo/A/A.csproj"),
        ],
      }),
    ]);
    const n = set.nodes[0]!;
    expect(n.byOrigin["parser:csproj"]).toEqual({
      version: "1.2.0",
      overrides: [
        { project: "A", version: "1.3.0" },
        { project: "B", version: "1.4.0" },
      ],
    });
    expect(packageAttrs(n.attrs)).toEqual({
      ok: true,
      value: {
        version: "1.2.0",
        overrides: [
          { project: "A", version: "1.3.0" },
          { project: "B", version: "1.4.0" },
        ],
      },
    });
  });

  it("the readers take the derivers' extra fields: a hook's implKind and failPolicy, impl command; a decision's amendedBy", () => {
    expect(hookAttrs({ event: "Stop", order: 2, impl: "command", implKind: "node", failPolicy: "open" })).toEqual({
      ok: true,
      value: { event: "Stop", order: 2, matcher: null, budgetMs: null, effect: null, impl: "command", implKind: "node", failPolicy: "open" },
    });
    expect(hookAttrs({ event: "Stop", order: 2, impl: "host" })).toMatchObject({ ok: true, value: { implKind: null, failPolicy: null } });
    expect(hookAttrs({ event: "Stop", order: 2, impl: "script", failPolicy: 3 })).toEqual(bad("failPolicy"));
    expect(decisionAttrs({ state: "in-code", amendedBy: ["D12", "D20"] })).toEqual({ ok: true, value: { summary: null, state: "in-code", successor: null, area: null, amendedBy: ["D12", "D20"] } });
    expect(decisionAttrs({ state: "amended", amendedBy: "D12" })).toMatchObject({ ok: true, value: { amendedBy: ["D12"] } });
    expect(decisionAttrs({ state: "in-code", amendedBy: 12 })).toEqual(bad("amendedBy"));
  });

  it("each reader reads its view's attributes", () => {
    expect(hookAttrs({ event: "PreToolUse", order: 4, matcher: "Bash", budgetMs: 500, effect: "deny", impl: "script" })).toEqual({
      ok: true,
      value: { event: "PreToolUse", order: 4, matcher: "Bash", budgetMs: 500, effect: "deny", impl: "script", implKind: null, failPolicy: null },
    });
    expect(hookAttrs({ event: "Stop", order: 1, impl: "host" })).toEqual({ ok: true, value: { event: "Stop", order: 1, matcher: null, budgetMs: null, effect: null, impl: "host", implKind: null, failPolicy: null } });
    expect(
      tableAttrs({
        module: "Tasks",
        columns: [
          { name: "Id", type: "long", key: "pk" },
          { name: "Title", type: "text" },
        ],
        indexes: [{ name: "IX" }],
        migration: "Initial",
      }),
    ).toEqual({
      ok: true,
      value: {
        module: "Tasks",
        columns: [
          { name: "Id", type: "long", key: "pk" },
          { name: "Title", type: "text", key: null },
        ],
        indexes: [{ name: "IX" }],
        checks: [],
        migration: "Initial",
      },
    });
    expect(
      edgeRefs({
        refs: [
          { column: "TaskId", soft: false },
          { column: "OwnerId", soft: true },
        ],
      }),
    ).toEqual({
      ok: true,
      value: [
        { column: "TaskId", soft: false },
        { column: "OwnerId", soft: true },
      ],
    });
    expect(packageAttrs({ version: "1.2.0", overrides: [{ project: "Cafe.Tests", version: "1.3.0" }] })).toEqual({ ok: true, value: { version: "1.2.0", overrides: [{ project: "Cafe.Tests", version: "1.3.0" }] } });
    expect(projectAttrs({ test: true })).toEqual({ ok: true, value: { test: true } });
    expect(projectAttrs({})).toEqual({ ok: true, value: { test: false } });
    expect(decisionAttrs({ summary: "One set.", state: "superseded", successor: "D12", area: "Graph" })).toEqual({ ok: true, value: { summary: "One set.", state: "superseded", successor: "D12", area: "Graph", amendedBy: [] } });
    expect(containerAttrs({ role: "store" })).toEqual({ ok: true, value: { role: "store" } });
    expect(
      scenarioAttrs({ name: "push", actors: ["cli", { id: "hub", label: "Hub", planned: true }], steps: [{ n: 1, from: "cli", to: "hub", label: "AtlasPush", kind: "call", file: "a.cs", line: 3, section: "send", state: "derived" }] }),
    ).toEqual({
      ok: true,
      value: {
        name: "push",
        actors: [
          { id: "cli", label: "cli", planned: false },
          { id: "hub", label: "Hub", planned: true },
        ],
        steps: [{ n: 1, from: "cli", to: "hub", label: "AtlasPush", kind: "call", file: "a.cs", line: 3, section: "send", state: "derived", node: null }],
      },
    });
    // D34: the node a step names (kind:key), when it names one
    const named = scenarioAttrs({ name: "push", actors: [], steps: [{ n: 1, from: "cli", to: "pipe", label: "rpc AtlasPush", node: "rpc:R@hub.HubMemory.AtlasPush" }] });
    expect(named.ok && named.value.steps[0]?.node).toBe("rpc:R@hub.HubMemory.AtlasPush");
    expect(deployAttrs({ declared: "auto", observed: "manual", state: "mismatch", access: { hub: "M", owner: "F" } })).toEqual({
      ok: true,
      value: { declared: "auto", installed: null, observed: "manual", state: "mismatch", access: { hub: "M", owner: "F" }, fact: null },
    });
  });

  it("malformed -> null with the field", () => {
    expect(hookAttrs({ event: "Stop", order: "first", impl: "script" })).toEqual(bad("order"));
    expect(hookAttrs({ event: "Stop", order: 1, impl: "binary" })).toEqual(bad("impl"));
    expect(hookAttrs({ order: 1, impl: "script" })).toEqual(bad("event"));
    expect(tableAttrs({ module: "M", columns: [{ name: "Id" }] })).toEqual(bad("columns"));
    expect(tableAttrs({ module: "M", columns: [{ name: "Id", type: "long", key: "primary" }] })).toEqual(bad("columns"));
    expect(tableAttrs({ module: 1, columns: [] })).toEqual(bad("module"));
    expect(edgeRefs({ refs: [{ column: 1, soft: false }] })).toEqual(bad("refs"));
    expect(edgeRefs({})).toEqual(bad("refs"));
    expect(packageAttrs({ version: 1 })).toEqual(bad("version"));
    expect(decisionAttrs({ summary: "x" })).toEqual(bad("state"));
    expect(decisionAttrs({ state: "x" })).toEqual(bad("state"));
    expect(containerAttrs({ role: "x" })).toEqual(bad("role"));
    expect(containerAttrs({ c4: "x" })).toEqual(bad("c4"));
    expect(scenarioAttrs({ name: "a", actors: [], steps: [{ n: "1", from: "a", to: "b", label: "x" }] })).toEqual(bad("steps"));
    expect(scenarioAttrs({ name: "a", actors: [], steps: [{ n: 1, from: "a", to: "b", label: "x", node: 7 }] })).toEqual(bad("steps"));
    expect(deployAttrs({ state: "maybe" })).toEqual(bad("state"));
    expect(deployAttrs({ state: "both", access: { hub: 3 } })).toEqual(bad("access"));
    expect(commitAttrs({ lastCommitAt: "2026-10-01", commitDays: ["yesterday"] }, "2026-10-09T00:00:00Z")).toEqual(bad("commitDays"));
  });

  it("componentAttrs reads methods and methodsTotal; a malformed methods entry -> null with the field methods", () => {
    const methods = [{ name: "Add", line: 12, rpcs: ["rpc:Tasks/Add"], tables: ["table:ubt_Task"] }];
    expect(componentAttrs({ kind: "class", namespace: "Hub.Tasks", project: "Hub.Core", registered: ["AddTasks"], methods, methodsTotal: 140 })).toEqual({
      ok: true,
      value: { kind: "class", namespace: "Hub.Tasks", project: "Hub.Core", registered: ["AddTasks"], methods, methodsTotal: 140 },
    });
    expect(componentAttrs({ kind: "class" })).toEqual({ ok: true, value: { kind: "class", namespace: null, project: null, registered: false, methods: [], methodsTotal: 0 } });
    expect(componentAttrs({ methods: [{ name: "Add", line: 1, rpcs: "rpc:x", tables: [] }] })).toEqual(bad("methods"));
    expect(componentAttrs({ methods: [{ line: 1, rpcs: [], tables: [] }] })).toEqual(bad("methods"));
    expect(componentAttrs({ methods, methodsTotal: -1 })).toEqual(bad("methodsTotal"));
    // fewer in all than listed is no total
    expect(componentAttrs({ methods, methodsTotal: 0 })).toEqual(bad("methodsTotal"));
  });

  it("commitAttrs computes commits30 and days ago against now or the as-of instant", () => {
    const a = { lastCommitAt: "2026-10-08T22:00:00Z", commitDays: ["2026-09-09", "2026-09-10", "2026-10-01", "2026-10-01", "2026-10-08"] };
    // now 09.10: 30 days = 10.09 .. 09.10 - 09.09 has left the window
    expect(commitAttrs(a, "2026-10-09T08:00:00Z")).toEqual({ ok: true, value: { ...a, commits30: 4, daysAgo: 1 } });
    // as of 01.10 noon: the dates after it do not count, nor does the last commit after it; 01.10 is "today"
    expect(commitAttrs(a, "2026-10-01T12:00:00Z")).toEqual({ ok: true, value: { ...a, commits30: 4, daysAgo: 0 } });
    expect(commitAttrs(a, "yesterday")).toEqual({ ok: false, field: "at" });
    expect(commitAttrs({}, "2026-10-09T08:00:00Z")).toEqual({ ok: true, value: { lastCommitAt: null, commitDays: [], commits30: 0, daysAgo: null } });
  });
});

describe("deployment: a named plain value", () => {
  it("fact names the declared and observed value; absent or empty, it is null", () => {
    const named = deployAttrs({ state: "mismatch", fact: "Start type", declared: "automatic", observed: "manual" });
    expect(named.ok && named.value.fact).toBe("Start type");
    const empty = deployAttrs({ state: "both", fact: "" });
    expect(empty.ok && empty.value.fact).toBeNull();
  });
});

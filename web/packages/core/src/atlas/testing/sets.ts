import type { AtlasSet } from "../views";
import { rawEdge, rawNode, row, setOf } from "./build";
export { cafeSet, cafeSets } from "./cafe";

const dec = (n: string, a: Record<string, unknown>) => rawNode(`decision:repo@${n}`, { label: n, attrs: [row("parser:decision-citations", { summary: `${n} says.`, ...a }, "docs/spec.md")] });

/** Decisions: area Graph holds D1 (in code, cited), D2 (superseded by D5, cited by notes.md) and five uncited D10-D14; area Atlas holds
 * D5 (cited) and D6 (amended, cited by a test). notes.md cites the superseded D2. */
export function decisionsSet(): AtlasSet {
  const graph = { state: "in-code", area: "Graph" };
  return setOf(
    "decisions",
    [
      dec("D1", graph),
      dec("D2", { state: "superseded", successor: "D5", area: "Graph" }),
      ...["D10", "D11", "D12", "D13", "D14"].map((n) => dec(n, graph)),
      dec("D5", { state: "in-code", area: "Atlas" }),
      dec("D6", { state: "amended", area: "Atlas" }),
      rawNode("file:repo/docs/spec.md", { label: "spec.md" }),
      rawNode("file:repo/docs/notes.md", { label: "notes.md" }),
      rawNode("file:repo/src/Graph.cs", { label: "Graph.cs" }),
      rawNode("file:repo/tests/GraphTests.cs", { label: "GraphTests.cs" }),
    ],
    [
      rawEdge("1", "file:repo/src/Graph.cs", "cites", "decision:repo@D1"),
      rawEdge("2", "file:repo/docs/notes.md", "cites", "decision:repo@D2"),
      rawEdge("3", "file:repo/src/Graph.cs", "cites", "decision:repo@D5"),
      rawEdge("4", "file:repo/tests/GraphTests.cs", "cites", "decision:repo@D6"),
      rawEdge("5", "file:repo/docs/spec.md", "implements", "decision:repo@D1"),
    ],
  );
}

const hook = (event: string, name: string, order: number, budgetMs: number, effect: string, impl = "script") =>
  rawNode(`hook:${event}:${name}`, { label: name, attrs: [row("parser:settings-hooks", { event, order, matcher: "Bash", budgetMs, effect, impl }, "settings.json", order)] });

/** Hooks: PreToolUse git-guard (order 4) after three others, Stop lint; git-guard and kettle share the rule clean-cups through their scripts. */
export function hooksSet(): AtlasSet {
  return setOf(
    "hooks",
    [
      hook("PreToolUse", "kettle", 1, 500, "deny"),
      hook("PreToolUse", "steam", 2, 300, "context", "host"),
      hook("PreToolUse", "cup-check", 3, 200, "observe"),
      hook("PreToolUse", "git-guard", 4, 1000, "deny"),
      hook("Stop", "lint", 1, 5000, "context"),
      hook("SessionStart", "hello", 1, 100, "context"),
      rawNode("rule:clean-cups"),
      rawNode("rule:no-decaf"),
      rawNode("script:kettle.js"),
      rawNode("script:git-guard.js"),
      rawNode("script:steam.ps1"),
      rawNode("script:lint.sh"),
    ],
    [
      rawEdge("1", "hook:PreToolUse:kettle", "runs", "script:kettle.js"),
      rawEdge("2", "hook:PreToolUse:git-guard", "runs", "script:git-guard.js"),
      rawEdge("3", "hook:PreToolUse:steam", "runs", "script:steam.ps1"),
      rawEdge("4", "hook:Stop:lint", "runs", "script:lint.sh"),
      rawEdge("5", "script:kettle.js", "implements", "rule:clean-cups"),
      rawEdge("6", "script:git-guard.js", "implements", "rule:clean-cups"),
      rawEdge("7", "script:steam.ps1", "implements", "rule:no-decaf"),
    ],
  );
}

const fact = (ref: string, a: Record<string, unknown> | null) => rawNode(ref, a === null ? {} : { attrs: [row("parser:deploy-probe", a, "probe:pc")] });
/** Deployment: the service (both), its account (observed only), the data directory (declared, not observed), the logs directory (a
 * mismatch), the pipe (both); access lines from the service to both directories. */
export function deploymentSet(): AtlasSet {
  return setOf(
    "deployment",
    [
      fact("service:AgentsHub", { state: "both", declared: "auto", observed: "auto" }),
      fact("account:NT SERVICE\\AgentsHub", { state: "observed", observed: "present" }),
      fact("directory:C:/ProgramData/AgentsHub", { state: "declared", declared: "present", access: { hub: "M", owner: "F" } }),
      fact("directory:C:/ProgramData/AgentsHub/logs", { state: "mismatch", declared: "M", observed: "R", access: { hub: "R", owner: "F" } }),
      fact("endpoint:pipe:agentshub", { state: "both" }),
    ],
    [
      rawEdge("1", "service:AgentsHub", "references", "account:NT SERVICE\\AgentsHub"),
      rawEdge("2", "service:AgentsHub", "references", "directory:C:/ProgramData/AgentsHub", { attrs: '{"access":"M","quiet":true}' }),
      rawEdge("3", "service:AgentsHub", "references", "directory:C:/ProgramData/AgentsHub/logs", { attrs: '{"access":"R"}' }),
      rawEdge("4", "service:AgentsHub", "references", "endpoint:pipe:agentshub"),
    ],
  );
}
const pk = { projectKeys: ["agents-hub"] };
const comp = (ns: string, name: string, methods: unknown[] = []) =>
  rawNode(`component:${ns}.${name}`, { ...pk, label: name, attrs: [row("parser:c4", { kind: "class", namespace: ns, project: "hub", registered: true, methods, methodsTotal: methods.length + 3 })] });
const m = (name: string, line: number, rpcs: string[], tables: string[]) => ({ name, line, rpcs, tables });

/** A project "agents-hub" with two repositories (a third repository belongs to "other"), the system and an external one, containers
 * cli -> hub -> db, and components of the hub in the modules Tasks, Memory and Graph (folder AgentsHub.Modules) and Indexing (folder
 * AgentsHub.Core): Memory calls Tasks, Tasks uses Graph; TaskService's methods Add and Get reach the rpcs and the table ubt_Task. */
export function projectSet(): AtlasSet {
  return setOf(
    "project",
    [
      rawNode("repo:C:/src/AgentsHub", { ...pk, label: "AgentsHub" }),
      rawNode("repo:C:/src/SampleApp", { ...pk, label: "SampleApp" }),
      rawNode("repo:C:/src/Other", { projectKeys: ["other"], label: "Other" }),
      rawNode("system:agents-hub", { ...pk, label: "Agents Hub" }),
      rawNode("system:github", { ...pk, label: "GitHub", attrs: [row("parser:planned", { planned: true, c4: "external" }, "planned/agents-hub.json")] }),
      rawNode("container:cli", { ...pk, label: "aghub", attrs: [row("parser:c4", { role: "client" })] }),
      rawNode("container:hub", { ...pk, label: "hub", attrs: [row("parser:c4", { role: "process" })] }),
      rawNode("container:db", { ...pk, label: "hub.db", attrs: [row("parser:c4", { role: "store" })] }),
      comp("AgentsHub.Modules.Tasks", "TaskService", [m("Add", 10, ["rpc:Tasks/Add"], ["table:ubt_Task"]), m("Get", 20, ["rpc:Tasks/Get"], ["table:ubt_Task"])]),
      comp("AgentsHub.Modules.Tasks", "TaskStore"),
      comp("AgentsHub.Modules.Memory", "FactService"),
      comp("AgentsHub.Modules.Graph", "GraphService"),
      comp("AgentsHub.Core.Indexing", "Indexer"),
      rawNode("cli-verb:task add", { ...pk }),
      rawNode("cli-verb:task show", { ...pk }),
      rawNode("rpc:Tasks/Add", { ...pk }),
      rawNode("rpc:Tasks/Get", { ...pk }),
      rawNode("table:ubt_Task", { ...pk }),
    ],
    [
      rawEdge("1", "system:agents-hub", "references", "system:github"),
      rawEdge("2", "container:cli", "references", "container:hub"),
      rawEdge("3", "container:hub", "references", "container:db"),
      rawEdge("4", "component:AgentsHub.Modules.Memory.FactService", "references", "component:AgentsHub.Modules.Tasks.TaskService"),
      rawEdge("5", "component:AgentsHub.Modules.Tasks.TaskService", "references", "component:AgentsHub.Modules.Graph.GraphService"),
      rawEdge("6", "component:AgentsHub.Modules.Tasks.TaskService", "references", "component:AgentsHub.Modules.Tasks.TaskStore"),
      rawEdge("7", "component:AgentsHub.Core.Indexing.Indexer", "references", "component:AgentsHub.Modules.Graph.GraphService"),
      rawEdge("8", "cli-verb:task add", "references", "rpc:Tasks/Add"),
      rawEdge("9", "cli-verb:task show", "references", "rpc:Tasks/Get"),
    ],
  );
}

const table = (name: string, module: string, columns: { name: string; type: string; key?: string }[]) =>
  rawNode(`table:repo@${name}`, { label: name, attrs: [row("parser:ef-model", { module, columns, indexes: [], migration: "Initial" })] });
const refs = (...r: [string, boolean][]) => JSON.stringify({ refs: r.map(([column, soft]) => ({ column, soft })) });

/** A data model: Tasks (ubt_Task, ubt_Comment -> ubt_Task by TaskId and by ParentId, ubt_Comment -> mem_Fact soft by FactId), Memory
 * (mem_Fact, mem_Source, mem_Source -> mem_Fact), Search (srch_Index: its feature switch is off); a snapshot file implements ubt_Task. */
export function dataModelSet(): AtlasSet {
  return setOf(
    "data-model",
    [
      table("ubt_Task", "Tasks", [
        { name: "Id", type: "long", key: "pk" },
        { name: "Title", type: "text" },
      ]),
      table("ubt_Comment", "Tasks", [
        { name: "Id", type: "long", key: "pk" },
        { name: "TaskId", type: "long", key: "fk" },
        { name: "ParentId", type: "long", key: "fk" },
        { name: "FactId", type: "text" },
      ]),
      table("mem_Fact", "Memory", [{ name: "Id", type: "long", key: "pk" }]),
      table("mem_Source", "Memory", [
        { name: "Id", type: "long", key: "pk" },
        { name: "FactId", type: "long", key: "fk" },
      ]),
      { ...table("srch_Index", "Search", [{ name: "Id", type: "long", key: "pk" }]), offSwitch: "Search:Enabled" },
      rawNode("file:repo/Migrations/Snapshot.cs", { label: "Snapshot.cs" }),
    ],
    [
      rawEdge("1", "table:repo@ubt_Comment", "references", "table:repo@ubt_Task", { attrs: refs(["TaskId", false], ["ParentId", false]) }),
      rawEdge("2", "table:repo@ubt_Comment", "references", "table:repo@mem_Fact", { attrs: refs(["FactId", true]) }),
      rawEdge("3", "table:repo@mem_Source", "references", "table:repo@mem_Fact", { attrs: refs(["FactId", false]) }),
      rawEdge("4", "file:repo/Migrations/Snapshot.cs", "implements", "table:repo@ubt_Task"),
    ],
  );
}
const proj = (name: string, test = false) => rawNode(`${test ? "test-project" : "solution-project"}:repo/${name}.csproj`, { label: name, attrs: [row("parser:csproj", { test }, `repo/${name}.csproj`)] });
const pkg = (name: string, version: string, overrides: { project: string; version: string }[] = []) => rawNode(`package:${name}`, { label: name, attrs: [row("parser:csproj", { version, overrides }, "Directory.Packages.props")] });
const P = (name: string, test = false) => `${test ? "test-project" : "solution-project"}:repo/${name}.csproj`;

/** Projects: App -> A, A -> B -> C -> A (a cycle of 3), Lib alone, Tests (a test project) -> App; packages: Grpc 1.2.0 (B overrides
 * it to 1.3.0: a conflict) used by A and B, Json 1.0.0 used by App, xunit 2.9.0 used by Tests. */
export function matrixSet(): AtlasSet {
  return setOf(
    "matrix",
    [proj("App"), proj("A"), proj("B"), proj("C"), proj("Lib"), proj("Tests", true), pkg("Grpc", "1.2.0", [{ project: "B", version: "1.3.0" }]), pkg("Json", "1.0.0"), pkg("xunit", "2.9.0")],
    [
      rawEdge("1", P("App"), "references", P("A")),
      rawEdge("2", P("A"), "references", P("B")),
      rawEdge("3", P("B"), "references", P("C")),
      rawEdge("4", P("C"), "references", P("A")),
      rawEdge("5", P("Tests", true), "references", P("App")),
      rawEdge("6", P("A"), "references", "package:Grpc"),
      rawEdge("7", P("B"), "references", "package:Grpc"),
      rawEdge("8", P("App"), "references", "package:Json"),
      rawEdge("9", P("Tests", true), "references", "package:xunit"),
    ],
  );
}

/** A scenario of `steps` steps in sections of `per` steps ("s1", "s2", ...) between four actors; step 3 is not derived. */
export function scenarioSet(steps = 64, per = 10, actors = ["cli", "hub", "store", "db"]): AtlasSet {
  const list = Array.from({ length: steps }, (_, i) => ({
    n: i + 1,
    from: actors[i % actors.length] as string,
    to: actors[(i + 1) % actors.length] as string,
    label: i % 2 === 0 ? `Tasks.Add${i}` : `writes row ${i}`,
    kind: "call",
    file: i === 2 ? null : `src/Step${i}.cs`,
    line: i === 2 ? null : 10 + i,
    section: `s${Math.floor(i / per) + 1}`,
    state: i === 2 ? "not-derived" : "derived",
  }));
  return setOf("dynamic", [
    rawNode("scenario:push", { label: "push", attrs: [row("parser:scenarios", { name: "push", actors: actors.map((a) => ({ id: a, label: a.toUpperCase(), planned: a === "db" })), steps: list }, "planned/scenarios.json")] }),
    rawNode("scenario:refresh", { label: "refresh", attrs: [row("parser:scenarios", { name: "refresh", actors: [], steps: list.slice(0, 2) }, "planned/scenarios.json")] }),
  ]);
}

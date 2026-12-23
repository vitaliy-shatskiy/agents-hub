import type { EdgeOrigin } from "../layout/types";
import type { IconName } from "../icons";

/** The node types; "missing" is a target that does not exist. */
export type NodeType = "task" | "fact" | "card" | "rule" | "skill" | "agent" | "hook" | "script" | "config" | "mcp" | "project" | "repo" | "worktree" | "session" | "doc" | "code" | "missing";
/** The edge types, in the order used everywhere. */
export type EdgeType = "links" | "mentions" | "cites" | "blocks" | "runs" | "part-of" | "touched-by";

/** Filter order, "missing" last. */
export const nodeTypes: readonly NodeType[] = ["task", "fact", "card", "rule", "skill", "agent", "hook", "script", "config", "mcp", "project", "repo", "worktree", "session", "doc", "code", "missing"];
export const edgeTypes: readonly EdgeType[] = ["links", "mentions", "cites", "blocks", "runs", "part-of", "touched-by"];

/** Every `NodeKinds` constant of the Graph module (D157); `worktree` and `session` have none. */
export const nodeKindType: Readonly<Record<string, NodeType>> = Object.freeze({
  task: "task",
  fact: "fact",
  card: "card",
  "card-ref": "missing",
  file: "doc",
  doc: "doc",
  decision: "doc",
  // a section of a past session's text, not a live session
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
  // a slash command: run like a script
  command: "script",
  "mcp-server": "mcp",
  rpc: "code",
  "cli-verb": "code",
  table: "code",
  package: "code",
  // the Atlas kinds; their face comes from `atlasKindFace`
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

/** The Atlas kinds' own icon and family, over their type's (D190). */
export const atlasKindFace: Readonly<Record<string, { icon: IconName; family: 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 }>> = Object.freeze({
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

export function kindFaceOf(kind: string, unresolved: boolean): { icon: IconName; family: 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 } {
  if (!unresolved && Object.prototype.hasOwnProperty.call(atlasKindFace, kind)) return atlasKindFace[kind] as { icon: IconName; family: 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 };
  const type = nodeTypeOf(kind, unresolved);
  return { icon: nodeIcon[type], family: nodeFamily[type] };
}

/** Every `EdgeKinds` constant (D157). */
export const edgeKindType: Readonly<Record<string, EdgeType>> = Object.freeze({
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

const own = (o: object, k: string) => Object.prototype.hasOwnProperty.call(o, k);

/** A node's display type: an unresolved node or an unknown kind is "missing". */
export function nodeTypeOf(kind: string, unresolved: boolean): NodeType {
  return !unresolved && own(nodeKindType, kind) ? (nodeKindType[kind] as NodeType) : "missing";
}

/** An edge's display type; a kind this table does not know yet reads as the generic "links". */
export function edgeTypeOf(kind: string): EdgeType {
  return own(edgeKindType, kind) ? (edgeKindType[kind] as EdgeType) : "links";
}

/** The label icon of an edge's origin: `agent` (by hand) -> user, a commit -> commit, anything parsed -> file. */
export function edgeOriginOf(origin: string): EdgeOrigin {
  if (origin === "agent" || origin === "user") return "user";
  if (origin === "commit" || origin.startsWith("commit:")) return "commit";
  return "file";
}

export const nodeIcon: Readonly<Record<NodeType, IconName>> = Object.freeze({
  task: "task",
  fact: "bookmark",
  card: "article",
  rule: "shield",
  skill: "puzzle",
  agent: "agents",
  hook: "pipeline",
  script: "terminal",
  config: "parameters",
  mcp: "connected",
  project: "project",
  repo: "vcs-root",
  worktree: "branches",
  session: "comment",
  doc: "file",
  code: "code",
  missing: "help",
});

/** The palette slot (viz-1..8) of each type; "missing" takes the card's. */
export const nodeFamily: Readonly<Record<NodeType, 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8>> = Object.freeze({
  task: 1,
  fact: 5,
  card: 5,
  rule: 2,
  skill: 2,
  agent: 2,
  hook: 6,
  script: 6,
  config: 6,
  mcp: 6,
  project: 3,
  repo: 3,
  worktree: 3,
  session: 7,
  doc: 8,
  code: 4,
  missing: 5,
});

export const nodeTypeKey = (t: NodeType): string => `graph.type.${t}`;
export const edgeTypeKey = (t: EdgeType): string => `graph.edge.${t}`;

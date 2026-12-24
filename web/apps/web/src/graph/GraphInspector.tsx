import { useEffect, useRef, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { getRequest, type IEnvironment } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import type { WalkNode } from "@agentshub/core/graph/view";
import { edgeOriginOf, nodeIcon, nodeTypeKey, nodeTypeOf, type NodeType } from "@agentshub/core/graph/vocab";
import { statusOrder } from "@agentshub/core/tasks/vocab";
import { navigate } from "../routes";
import { Button } from "../ui/Button";
import { Badge, Chip } from "../ui/Chip";
import { Inspector, NothingSelected } from "../ui/Inspector";
import { ProjectBadge, WorkMarker } from "../ui/ProjectBadge";
import { TaskStatus } from "../ui/TaskStatus";
import { ToolWindow } from "../ui/ToolWindow";
import { Banner, Icon, InlineStatus } from "../ui/ui";
import { parentDir, repeated } from "./parentDir";
import type { GraphInspectorQuery, GraphInspectorQuery$data } from "./__generated__/GraphInspectorQuery.graphql";

export const edgePageSize = 100;
export const pileListed = 12;

const inspectorQuery = graphql`
  query GraphInspectorQuery($ref: String!, $scope: GraphScopeInput, $first: Int!, $after: String) {
    graphNode(ref: $ref, scope: $scope) {
      ref
      kind
      key
      label
      work
      unresolved
      fact {
        stale
        retired
        staleReason
      }
      task {
        code
        title
        status
        project
        colourSlot
      }
      edges(first: $first, after: $after) {
        total
        byKind {
          kind
          count
        }
        pageInfo {
          hasNextPage
          endCursor
        }
        edges {
          cursor
          node {
            outgoing
            edge {
              id
              from
              to
              kind
              origin
              sourcePath
              work
            }
            other {
              ref
              kind
              key
              label
              work
              unresolved
              task {
                code
                title
                status
                project
                colourSlot
              }
            }
          }
        }
      }
    }
  }
`;

export interface PileInfo {
  type: string;
  count: number;
  members: WalkNode[];
}

export interface GraphInspectorProps {
  selected: string | null;
  node: WalkNode | null;
  pile: PileInfo | null;
  scope: { project: string | null; org: string | null };
  isFocus: boolean;
  readStamp?: number;
  onFocus: (ref: string) => void;
  onClose?: () => void;
}

type Node = NonNullable<GraphInspectorQuery$data["graphNode"]>;
type EdgeRow = Node["edges"]["edges"][number];

interface Loaded {
  node: Node;
  edges: EdgeRow[];
  total: number;
  byKind: readonly { kind: string; count: number }[];
  hasNext: boolean;
  end: string | null;
}
type More = "idle" | "loading" | { failed: string };
type State = { k: "loading" } | { k: "failed"; reason: string } | { k: "absent" } | { k: "ready"; data: Loaded; more: More };

const notFoundOnly = (e: unknown) => errorsOf(e).length > 0 && errorsOf(e).every((x) => x?.extensions?.code === "NOT_FOUND");
const errorsOf = (e: unknown) => (e as { source?: { errors?: { message?: unknown; extensions?: { code?: unknown } }[] } } | null)?.source?.errors ?? [];
function messageOf(e: unknown): string {
  const m = errorsOf(e).find((x) => typeof x?.message === "string")?.message;
  return typeof m === "string" ? m : e instanceof Error ? e.message : String(e);
}

/** `graphNode` is nullable and `fetchQuery` drops errors, so the raw response is read: null with only NOT_FOUND is
 * "no such node"; any other error is a failed read. */
async function readPage(env: IEnvironment, ref: string, scope: GraphInspectorProps["scope"], after: string | null): Promise<GraphInspectorQuery$data | null> {
  const variables: GraphInspectorQuery["variables"] = { ref, scope: scope.project || scope.org ? { project: scope.project, org: scope.org } : null, first: edgePageSize, after };
  const res = await env.getNetwork().execute(getRequest(inspectorQuery).params, variables, { force: true }).toPromise();
  const payload = (Array.isArray(res) ? res[0] : res) as { data?: GraphInspectorQuery$data | null; errors?: { message?: unknown; extensions?: { code?: unknown } }[] } | undefined;
  const errors = payload?.errors ?? [];
  const data = payload?.data ?? null;
  if (errors.length > 0 && (data?.graphNode != null || errors.some((x) => x.extensions?.code !== "NOT_FOUND"))) {
    throw Object.assign(new Error(String(errors.find((x) => typeof x.message === "string")?.message ?? t("graphInspector.readFailed"))), { source: { errors } });
  }
  return data;
}

export function useNodeName(ref: string | null, scope: GraphInspectorProps["scope"]): string | null {
  const env = useRelayEnvironment();
  const [named, setNamed] = useState<{ ref: string; name: string } | null>(null);
  const { project, org } = scope;
  useEffect(() => {
    if (!ref) return;
    let live = true;
    const variables: GraphInspectorQuery["variables"] = { ref, scope: project || org ? { project, org } : null, first: 1, after: null };
    env
      .getNetwork()
      .execute(getRequest(inspectorQuery).params, variables, { force: true })
      .toPromise()
      .then(
        (res) => {
          const n = ((Array.isArray(res) ? res[0] : res) as { data?: GraphInspectorQuery$data | null } | undefined)?.data?.graphNode;
          const name = n ? nameOf(n) : "";
          if (live && name) setNamed({ ref, name });
        },
        // A failed read keeps the fallback name; the paths' own read reports failures.
        () => undefined,
      );
    return () => {
      live = false;
    };
  }, [env, ref, project, org]);
  return named && named.ref === ref ? named.name : null;
}

export function openRoute(kind: string, key: string, taskCode: string | null): string | null {
  return kind === "task" ? `/tasks/${encodeURIComponent(taskCode ?? key)}` : null;
}

export function originText(origin: string, sourcePath: string | null): string {
  const o = edgeOriginOf(origin);
  if (o === "user") return t("graphInspector.origin.hand");
  if (o === "commit") return t("graphInspector.origin.commit");
  return sourcePath ? t("graphInspector.origin.file", { path: sourcePath }) : t("graphInspector.origin.fileUnknown");
}

const typeWord = (type: NodeType) => t(nodeTypeKey(type) as "graph.type.task");
const nameOf = (n: { label: string; key: string; ref?: string; task?: { title: string } | null }) => n.task?.title || n.label || n.key || n.ref || "";

function TaskFace({ task }: { task: NonNullable<Node["task"]> }) {
  const status = statusOrder.find((s) => s === task.status.toLowerCase());
  return (
    <div className="ah-inspector__section">
      {/* An unconfirmed project has no colour slot: no swatch. */}
      <ProjectBadge color={task.colourSlot ?? null} code={task.project} unconfirmed={task.colourSlot === null || task.colourSlot === undefined} />
      {status ? (
        <TaskStatus status={status} />
      ) : (
        <Chip tone="neutral" icon={false}>
          {task.status}
        </Chip>
      )}
    </div>
  );
}

function FactFace({ fact }: { fact: NonNullable<Node["fact"]> }) {
  return (
    <div className="ah-inspector__section">
      {fact.retired ? (
        <Chip tone="neutral" icon="time">
          {t("graphInspector.retired")}
        </Chip>
      ) : fact.stale ? (
        <Chip tone="warning">{t("graphInspector.check")}</Chip>
      ) : (
        <Chip tone="success">{t("graphInspector.fresh")}</Chip>
      )}
      {fact.stale && fact.staleReason && <p className="ah-secondary">{fact.staleReason}</p>}
    </div>
  );
}

function CopyKey({ text }: { text: string }) {
  const [copied, setCopied] = useState(false);
  return (
    <span className="ah-inspector__key">
      <code className="ah-mono">{text}</code>
      <Button
        small
        variant="ghost"
        iconOnly
        icon="copy"
        label={copied ? t("common.copied") : t("common.copy")}
        onClick={() =>
          void navigator.clipboard?.writeText(text).then(
            () => setCopied(true),
            () => undefined,
          )
        }
      />
    </span>
  );
}

function EdgeList({ data, onFocus }: { data: Loaded; onFocus: (ref: string) => void }) {
  const kinds = data.byKind.filter((k) => k.count > 0);
  return (
    <div className="ah-links ah-graph__links">
      {kinds.map((k) => (
        <section key={k.kind} className="ah-links__group" aria-label={t("graphInspector.edgeGroup", { kind: k.kind, count: k.count })}>
          <h4 className="ah-rule-title">
            <span className="ah-mono">{k.kind}</span>
            <Badge>{k.count}</Badge>
          </h4>
          {data.edges
            .filter((r) => r.node.edge.kind === k.kind)
            .map((r, _, rows) => {
              const other = r.node.other;
              const name = nameOf(other);
              const folder = repeated(rows.map((x) => nameOf(x.node.other))).has(name) ? parentDir(other.key || other.ref) : "";
              const dir = r.node.outgoing ? t("graphInspector.outgoing") : t("graphInspector.incoming");
              const origin = originText(r.node.edge.origin, r.node.edge.sourcePath ?? null);
              return (
                <button key={r.node.edge.id} type="button" className="ah-links__row" aria-label={t("graphInspector.focusRow", { name })} title={`${other.ref}\n${origin}`} onClick={() => onFocus(other.ref)}>
                  <Icon name={r.node.outgoing ? "arrow-right" : "arrow-left"} size={12} label={dir} />
                  <Icon name={nodeIcon[nodeTypeOf(other.kind, other.unresolved)]} size={12} />
                  <span className="ah-links__title">{name}</span>
                  {folder && (
                    <span className="ah-links__dir" data-dir="">
                      {folder}
                    </span>
                  )}
                  <span className="ah-links__end">{originText(r.node.edge.origin, null)}</span>
                </button>
              );
            })}
        </section>
      ))}
    </div>
  );
}

function NodeBody({ selected, node, scope, isFocus, onFocus, readStamp }: Omit<GraphInspectorProps, "selected" | "pile"> & { selected: string }) {
  const env = useRelayEnvironment();
  const [s, setS] = useState<State>({ k: "loading" });
  const gen = useRef(0);
  const { project, org } = scope;

  useEffect(() => {
    const mine = ++gen.current;
    setS({ k: "loading" });
    readPage(env, selected, { project, org }, null).then(
      (d) => {
        if (mine !== gen.current) return;
        const n = d?.graphNode;
        if (!n) return setS({ k: "absent" });
        setS({ k: "ready", more: "idle", data: { node: n, edges: [...n.edges.edges], total: n.edges.total, byKind: n.edges.byKind, hasNext: n.edges.pageInfo.hasNextPage, end: n.edges.pageInfo.endCursor ?? null } });
      },
      (e: unknown) => {
        if (mine !== gen.current) return;
        setS(notFoundOnly(e) ? { k: "absent" } : { k: "failed", reason: messageOf(e) });
      },
    );
    return () => {
      gen.current++;
    };
  }, [env, selected, project, org, readStamp]);

  const showMore = () => {
    if (s.k !== "ready" || s.more === "loading" || !s.data.hasNext) return;
    const mine = gen.current;
    setS({ ...s, more: "loading" });
    readPage(env, selected, { project, org }, s.data.end).then(
      (d) => {
        if (mine !== gen.current) return;
        const page = d?.graphNode?.edges;
        setS((p) => {
          if (p.k !== "ready") return p;
          if (!page) return { ...p, more: { failed: t("graphInspector.noAnswer") } };
          const seen = new Set(p.data.edges.map((r) => r.node.edge.id));
          const added = page.edges.filter((r) => !seen.has(r.node.edge.id));
          return { k: "ready", more: "idle", data: { ...p.data, edges: [...p.data.edges, ...added], total: page.total, byKind: page.byKind, hasNext: page.pageInfo.hasNextPage, end: page.pageInfo.endCursor ?? p.data.end } };
        });
      },
      (e: unknown) => {
        if (mine !== gen.current) return;
        setS((p) => (p.k === "ready" ? { ...p, more: { failed: messageOf(e) } } : p));
      },
    );
  };

  if (s.k === "loading") return <InlineStatus busy>{t("graphInspector.loading")}</InlineStatus>;
  if (s.k === "failed") return <Banner tone="error">{t("graphInspector.failed", { reason: s.reason })}</Banner>;
  // A missing target offers nothing to write (D155). It arrives as a live `unresolved` node; a null is the same node
  // read after it went.
  const missingText = (kind: string, key: string) => (kind === "card-ref" ? t("graphInspector.missingCard", { slug: key }) : t("graphInspector.missingNode", { key }));
  if (s.k === "absent") {
    const i = selected.indexOf(":");
    const kind = node?.kind ?? selected.slice(0, i);
    const key = node?.key ?? selected.slice(i + 1);
    return (
      <p className="ah-inspector__section" role="status">
        {node?.unresolved || kind === "card-ref" ? missingText(kind, key) : t("graphInspector.notVisible", { ref: selected })}
      </p>
    );
  }

  const { data } = s;
  const n = data.node;
  if (n.unresolved) {
    return (
      <p className="ah-inspector__section" role="status">
        {missingText(n.kind, n.key)}
      </p>
    );
  }
  const type = nodeTypeOf(n.kind, n.unresolved);
  const route = openRoute(n.kind, n.key, n.task?.code ?? null);
  return (
    <Inspector
      title={nameOf(n)}
      footer={
        <>
          {!isFocus && (
            <Button variant="primary" icon="connected" onClick={() => onFocus(n.ref)}>
              {t("graphInspector.focus")}
            </Button>
          )}
          {route && (
            <Button icon="arrow-right" onClick={() => navigate(route)}>
              {t("graphInspector.open")}
            </Button>
          )}
        </>
      }
    >
      <div className="ah-inspector__section">
        <Chip tone="neutral" icon={nodeIcon[type]}>
          {typeWord(type)}
        </Chip>
        {n.work && <WorkMarker />}
        <CopyKey text={n.key} />
      </div>
      {n.task && <TaskFace task={n.task} />}
      {n.fact && <FactFace fact={n.fact} />}
      <div className="ah-inspector__section">
        <p className="ah-secondary">{data.hasNext ? t("graphInspector.edgesPaged", { shown: data.edges.length, total: data.total }) : t("graphInspector.edgesAll", { total: data.total })}</p>
        <EdgeList data={data} onFocus={onFocus} />
        {typeof s.more === "object" && <Banner tone="error">{t("graphInspector.moreFailed", { reason: s.more.failed })}</Banner>}
        {data.hasNext && (
          <Button small onClick={showMore} disabled={s.more === "loading"}>
            {t("graphInspector.showMore")}
          </Button>
        )}
      </div>
    </Inspector>
  );
}

function PileBody({ pile }: { pile: PileInfo }) {
  const type = nodeTypeOf(pile.type, pile.type === "missing");
  const shown = pile.members.slice(0, pileListed);
  return (
    <Inspector title={typeWord(type)}>
      <div className="ah-inspector__section">
        <p>{t("graphInspector.pile", { count: pile.count })}</p>
        <p className="ah-secondary">{t("graphInspector.pileMembers", { count: shown.length })}</p>
        <ul className="ah-links">
          {shown.map((m) => (
            <li key={m.ref} className="ah-links__row" title={m.ref}>
              <Icon name={nodeIcon[nodeTypeOf(m.kind, m.unresolved)]} size={12} />
              <span className="ah-links__title">{nameOf(m)}</span>
            </li>
          ))}
        </ul>
      </div>
    </Inspector>
  );
}

/** Edge counts are the server's, over all of them. A failed read is an error, never an empty node. */
export function GraphInspector(p: GraphInspectorProps) {
  return (
    <div style={{ display: "grid", gridTemplateRows: "minmax(0, 1fr)", flex: "1 1 0", minHeight: 0 }}>
      <ToolWindow title={t("graphInspector.title")} collapsible={!!p.onClose} collapsed={false} onCollapse={(c) => c && p.onClose?.()}>
        {p.pile ? (
          <PileBody pile={p.pile} />
        ) : p.selected?.startsWith("pile:") ? (
          <div className="ah-inspector__section ah-secondary">{t("graphInspector.pileGone")}</div>
        ) : p.selected ? (
          <NodeBody selected={p.selected} node={p.node} scope={p.scope} isFocus={p.isFocus} onFocus={p.onFocus} readStamp={p.readStamp} />
        ) : (
          <NothingSelected hint={t("graphInspector.none")} />
        )}
      </ToolWindow>
    </div>
  );
}

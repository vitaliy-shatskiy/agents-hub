import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { nodeIcon, nodeTypeKey, nodeTypeOf, type NodeType } from "@agentshub/core/graph/vocab";
import { Badge } from "../ui/Chip";
import { Kbd } from "../ui/Kbd";
import { Banner, Icon, InlineStatus } from "../ui/ui";
import { parentDir, repeated } from "./parentDir";
import type { GraphSearchQuery, GraphSearchQuery$data } from "./__generated__/GraphSearchQuery.graphql";

export const searchDebounceMs = 150;

const searchQuery = graphql`
  query GraphSearchQuery($text: String!, $scope: GraphScopeInput) {
    graphSearch(text: $text, scope: $scope) {
      capped
      nodes {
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
`;

export interface GraphSearchProps {
  scope: { project: string | null; org: string | null };
  onPick: (ref: string) => void;
  onEscape: () => void;
}

type Found = GraphSearchQuery$data["graphSearch"]["nodes"][number];
interface Answer {
  text: string;
  nodes: readonly Found[];
  capped: boolean;
}
interface Group {
  type: NodeType;
  nodes: Found[];
}

/** The server ranks key matches first, so groups come in the order their first match arrives. */
function groupsOf(nodes: readonly Found[]): Group[] {
  const groups = new Map<NodeType, Group>();
  for (const n of nodes) {
    const type = nodeTypeOf(n.kind, n.unresolved);
    const g = groups.get(type) ?? { type, nodes: [] };
    g.nodes.push(n);
    groups.set(type, g);
  }
  return [...groups.values()];
}

const errorMessage = (e: unknown): string => {
  const errors = (e as { source?: { errors?: { message?: unknown }[] } } | null)?.source?.errors;
  const m = errors?.find((x) => typeof x?.message === "string")?.message;
  return typeof m === "string" ? m : e instanceof Error ? e.message : String(e);
};

/** An Enter typed before the answer waits for it. Keys typed here never reach the explorer's shortcuts. */
export function GraphSearch({ scope, onPick, onEscape }: GraphSearchProps) {
  const env = useRelayEnvironment();
  const [text, setText] = useState("");
  const [answer, setAnswer] = useState<Answer | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const list = useRef<HTMLDivElement>(null);
  const now = useRef({ seq: 0, text: "", enter: false });
  const { project, org } = scope;
  const trimmed = text.trim();

  useEffect(() => {
    const cur = now.current;
    cur.seq++;
    cur.text = trimmed;
    cur.enter = false;
    setFailed(null);
    if (trimmed === "") {
      setAnswer(null);
      setFailed(null);
      setBusy(false);
      return;
    }
    const mine = cur.seq;
    setBusy(true);
    const timer = setTimeout(() => {
      fetchQuery<GraphSearchQuery>(env, searchQuery, { text: trimmed, scope: project || org ? { project, org } : null }, { fetchPolicy: "network-only" })
        .toPromise()
        .then(
          (d) => {
            if (mine !== cur.seq) return;
            const nodes = d?.graphSearch.nodes ?? [];
            setBusy(false);
            setFailed(null);
            setAnswer({ text: trimmed, nodes, capped: d?.graphSearch.capped ?? false });
            if (cur.enter) {
              cur.enter = false;
              const first = groupsOf(nodes)[0]?.nodes[0];
              if (first) onPickRef.current(first.ref);
            }
          },
          (e: unknown) => {
            if (mine !== cur.seq) return;
            cur.enter = false;
            setBusy(false);
            setAnswer(null);
            setFailed(errorMessage(e));
          },
        );
    }, searchDebounceMs);
    return () => clearTimeout(timer);
  }, [env, trimmed, project, org]);

  const onPickRef = useRef(onPick);
  onPickRef.current = onPick;

  const groups = answer && answer.text === trimmed ? groupsOf(answer.nodes) : [];
  const first = groups[0]?.nodes[0];

  const rows = () => Array.from(list.current?.querySelectorAll<HTMLElement>("button[data-result]") ?? []);
  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    // Chords (Ctrl+K, Alt+digit) are the shell's.
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    if (e.key === "Enter") {
      e.preventDefault();
      if (trimmed === "") return;
      if (answer && answer.text === trimmed && !busy) {
        if (first) onPick(first.ref);
      } else now.current.enter = true;
    } else if (e.key === "Escape") {
      e.preventDefault();
      now.current.enter = false;
      onEscape();
    } else if (e.key === "ArrowDown") {
      e.preventDefault();
      rows()[0]?.focus();
    }
  };
  const onRowKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    // A key on a result must not reach the explorer's depth, fit, refresh or back keys.
    if (e.key.length === 1 || e.key === "Backspace") {
      e.stopPropagation();
      return;
    }
    const all = rows();
    const at = all.indexOf(e.currentTarget);
    if (e.key === "ArrowDown") all[Math.min(at + 1, all.length - 1)]?.focus();
    else if (e.key === "ArrowUp") (at > 0 ? all[at - 1] : e.currentTarget.closest("[data-search]")?.querySelector<HTMLElement>("input"))?.focus();
    else if (e.key === "Escape") onEscape();
    else return;
    e.preventDefault();
  };

  return (
    <div data-search="" className="min-w-0">
      <label className="ah-input">
        <Icon name="search" />
        <input
          name="graph-search"
          className="ah-input__el"
          type="search"
          value={text}
          placeholder={t("graphInspector.search.placeholder")}
          aria-label={t("graphInspector.search.label")}
          autoComplete="off"
          spellCheck={false}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={onKeyDown}
          onBlur={() => (now.current.enter = false)}
        />
        <Kbd>/</Kbd>
      </label>
      <div ref={list} aria-live="polite" className="ah-graph__links">
        {busy && trimmed !== "" && <InlineStatus busy>{t("graphInspector.search.searching")}</InlineStatus>}
        {failed && <Banner tone="error">{t("graphInspector.search.failed", { reason: failed })}</Banner>}
        {!busy && !failed && answer && answer.text === trimmed && answer.nodes.length === 0 && <p className="ah-secondary">{t("graphInspector.search.empty", { text: trimmed })}</p>}
        {groups.map((g) => (
          <section key={g.type} className="ah-links__group" aria-label={t("graphInspector.search.group", { type: t(nodeTypeKey(g.type) as "graph.type.task"), count: g.nodes.length })}>
            <h4 className="ah-rule-title">
              <Icon name={nodeIcon[g.type]} size={12} />
              <span>{t(nodeTypeKey(g.type) as "graph.type.task")}</span>
              <Badge>{g.nodes.length}</Badge>
            </h4>
            {g.nodes.map((n, _, all) => (
              <button key={n.ref} type="button" data-result="" className="ah-links__row" title={n.ref} onClick={() => onPick(n.ref)} onKeyDown={onRowKeyDown}>
                <span className="ah-links__title">{n.task?.title || n.label || n.key}</span>
                {repeated(all.map((x) => x.task?.title || x.label || x.key)).has(n.task?.title || n.label || n.key) && parentDir(n.key || n.ref) && (
                  <span className="ah-links__dir" data-dir="">
                    {parentDir(n.key || n.ref)}
                  </span>
                )}
                {n.task?.code && <span className="ah-links__end ah-mono">{n.task.code}</span>}
              </button>
            ))}
          </section>
        ))}
        {answer && answer.text === trimmed && answer.capped && <p className="ah-secondary">{t("graphInspector.search.capped")}</p>}
      </div>
    </div>
  );
}

import { t } from "@agentshub/core/i18n/t";
import { nodeIcon, nodeTypeOf } from "@agentshub/core/graph/vocab";
import { Button } from "../ui/Button";
import { EmptyState } from "../ui/EmptyState";
import { Skeleton } from "../ui/Skeleton";
import { CommandBlock, Icon } from "../ui/ui";
import { useGraphStart, type StartNode } from "./useGraphStart";

export interface GraphStartProps {
  scope: { project: string | null; org: string | null };
  onPick: (ref: string) => void;
  /** Opens the node search of the left column. */
  onSearch: () => void;
}

/** The canvas before a node is chosen: what the page answers and where to start, or why there is nothing to choose. */
export function GraphStart({ scope, onPick, onSearch }: GraphStartProps) {
  const [read, retry] = useGraphStart(scope);
  if (read.state === "loading") return <Skeleton variant="block" height="100%" label={t("graphFrame.loading")} delay={300} />;
  if (read.state === "failed") return <EmptyState icon="exception" title={t("graphFrame.start.failed")} actions={<Button onClick={retry}>{t("common.retry")}</Button>} />;
  if (read.state === "off")
    return (
      <EmptyState icon="branches" title={t("graphFrame.off.title")} actions={<CommandBlock command={t("graphFrame.off.command")} />}>
        {t("graphFrame.off.text")}
      </EmptyState>
    );
  if (read.nodes.length === 0)
    return (
      <EmptyState icon="branches" title={t(scope.project || scope.org ? "graphFrame.empty.titleScope" : "graphFrame.empty.title")}>
        {t("graphFrame.empty.text")}
      </EmptyState>
    );
  return (
    <EmptyState
      icon="branches"
      title={t("graphFrame.start.title")}
      actions={
        <div className="ah-graph__start">
          <Button variant="primary" icon="search" kbd="/" onClick={onSearch}>
            {t("graphFrame.start.search")}
          </Button>
          <section aria-labelledby="graph-start-newest">
            <h4 className="ah-rule-title" id="graph-start-newest">
              {t("graphFrame.start.newest")}
            </h4>
            {read.nodes.map((n) => (
              <StartRow key={n.ref} node={n} onPick={onPick} />
            ))}
          </section>
        </div>
      }
    >
      {t("graphFrame.start.text")}
    </EmptyState>
  );
}

function StartRow({ node, onPick }: { node: StartNode; onPick: (ref: string) => void }) {
  return (
    <button type="button" className="ah-links__row" title={node.ref} onClick={() => onPick(node.ref)}>
      <Icon name={nodeIcon[nodeTypeOf(node.kind, node.unresolved)]} />
      <span className="ah-links__title">{node.task?.title || node.label || node.key}</span>
      {node.task && <span className="ah-links__end ah-mono">{node.task.code}</span>}
    </button>
  );
}

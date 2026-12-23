import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { FilterRow } from "@agentshub/core/graph/view";
import { edgeTypeKey, nodeFamily, nodeIcon, nodeTypeKey, type EdgeType, type NodeType } from "@agentshub/core/graph/vocab";
import { FilterList } from "../ui/FilterList";
import { ToolWindow } from "../ui/ToolWindow";

export interface GraphSidebarProps {
  search?: ReactNode;
  nodeRows: readonly FilterRow<NodeType>[];
  edgeRows: readonly FilterRow<EdgeType>[];
  badge: { nodes: number; edges: number };
  onNodeType: (type: NodeType, shown: boolean) => void;
  onEdgeType: (type: EdgeType, shown: boolean) => void;
  describedBy?: string;
  collapsed: boolean;
  onCollapse: (collapsed: boolean) => void;
}

/** A checked row is in view; an unchecked one still shows the count it hides. Each badge is the footer's number. */
export function GraphSidebar(p: GraphSidebarProps) {
  return (
    <ToolWindow title={t("graphFrame.sidebarTitle")} label={t("graphFrame.sidebar")} collapsible collapsed={p.collapsed} onCollapse={p.onCollapse}>
      {p.search && (
        <div className="ah-graph__search" data-graph-search="">
          {p.search}
        </div>
      )}
      <FilterList
        id="nodes"
        block="ah-graph"
        title={t("graphFrame.nodeTypes")}
        badge={p.badge.nodes}
        describedBy={p.describedBy}
        rows={p.nodeRows.map((r) => ({
          id: r.type,
          word: t(nodeTypeKey(r.type) as "graph.type.task"),
          count: r.count,
          checked: r.checked,
          disabled: r.disabled,
          family: nodeFamily[r.type],
          icon: nodeIcon[r.type],
          data: { "data-node-type": r.type, "data-count": r.count },
        }))}
        onChange={(type, on) => p.onNodeType(type as NodeType, on)}
      />
      <FilterList
        id="edges"
        block="ah-graph"
        title={t("graphFrame.edgeTypes")}
        badge={p.badge.edges}
        describedBy={p.describedBy}
        rows={p.edgeRows.map((r) => ({ id: r.type, word: t(edgeTypeKey(r.type) as "graph.edge.links"), count: r.count, checked: r.checked, disabled: r.disabled, data: { "data-edge-type": r.type, "data-count": r.count } }))}
        onChange={(type, on) => p.onEdgeType(type as EdgeType, on)}
      />
    </ToolWindow>
  );
}

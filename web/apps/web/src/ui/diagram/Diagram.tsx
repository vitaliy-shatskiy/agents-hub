import { useMemo, useRef, type KeyboardEvent } from "react";
import type { IconName } from "@agentshub/core/icons";
import { nearestInDirection } from "@agentshub/core/layout/nav";
import type { EdgeOrigin, GraphLayout, Id, Line, SelectedLayout, Tone } from "@agentshub/core/layout/types";
import { DiagramGroup } from "./DiagramGroup";
import { DiagramNode, type NodeFace } from "./DiagramNode";
import { EdgeLabel } from "./EdgeLabel";
import { EntityTable, type EntityTableProps } from "../atlas/EntityTable";
import { cx } from "../ui";

export type { NodeFace } from "./DiagramNode";

/** The layout gives the box its height (30 + 24 x rows). */
export type EntityFace = Pick<EntityTableProps, "name" | "columns" | "more" | "moreTitle" | "state" | "tag" | "count" | "icon" | "end" | "tooltip" | "flags">;

export interface DiagramProps {
  label: string;
  layout: GraphLayout;
  view: SelectedLayout;
  faces: ReadonlyMap<Id, NodeFace>;
  entities?: ReadonlyMap<Id, EntityFace>;
  focusId: Id | null;
  selectedId: Id | null;
  onSelect: (id: Id | null) => void;
  onOpen: (id: Id) => void;
  openTip?: string;
}

const ARROWS = { ArrowUp: "up", ArrowDown: "down", ArrowLeft: "left", ArrowRight: "right" } as const;
const ORIGIN_ICON: Record<EdgeOrigin, IconName | undefined> = { file: undefined, user: "user", commit: "commit" };
const HEAD_LENGTH = 8;
const HEAD_HALF = 4;
/** A missing face reads as its id, so it shows on the canvas instead of throwing. */
const unknownFace = (id: Id): NodeFace => ({ title: id, subtitle: "", icon: "unrelated", family: 1, tooltip: id });

const sign = (n: number) => (n > 0 ? 1 : n < 0 ? -1 : 0);

function head(tip: readonly [number, number], from: readonly [number, number] | undefined): string | null {
  if (!from) return null;
  const dx = tip[0] - from[0];
  const dy = tip[1] - from[1];
  const horizontal = Math.abs(dx) >= Math.abs(dy);
  const ux = horizontal ? sign(dx) : 0;
  const uy = horizontal ? 0 : sign(dy);
  if (ux === 0 && uy === 0) return null;
  const x = tip[0] + 0.5;
  const y = tip[1] + 0.5;
  const bx = x - HEAD_LENGTH * ux;
  const by = y - HEAD_LENGTH * uy;
  return [
    [x, y],
    [bx - HEAD_HALF * uy, by + HEAD_HALF * ux],
    [bx + HEAD_HALF * uy, by - HEAD_HALF * ux],
  ]
    .map((p) => p.join(","))
    .join(" ");
}

function otherEnd(points: Line["points"], index: number, step: 1 | -1): readonly [number, number] | undefined {
  const at = points[index];
  for (let i = index + step; i >= 0 && i < points.length; i += step) {
    const p = points[i];
    if (at && p && (p[0] !== at[0] || p[1] !== at[1])) return p;
  }
  return undefined;
}

function LineMark({ line, tone }: { line: Line; tone: Tone }) {
  const d = line.points.map(([x, y], i) => `${i ? "L" : "M"}${x + 0.5} ${y + 0.5}`).join(" ");
  const first = line.points[0];
  const last = line.points[line.points.length - 1];
  const heads = [line.headA && first ? head(first, otherEnd(line.points, 0, 1)) : null, line.headB && last ? head(last, otherEnd(line.points, line.points.length - 1, -1)) : null];
  return (
    <g>
      <path
        className={cx("ah-edge", line.planned && "ah-edge--planned", line.diff && `ah-edge--${line.diff}`, tone === "selected" && "ah-edge--selected", tone === "dimmed" && "ah-edge--dimmed")}
        d={d}
        data-edge={line.id}
        data-diff={line.diff}
      />
      {heads.map(
        (points, i) =>
          points && (
            <polygon key={i} className={cx("ah-edge-head", line.diff && `ah-edge-head--${line.diff}`, tone === "selected" && "ah-edge-head--selected", tone === "dimmed" && "ah-edge-head--dimmed")} points={points} data-edge-head={line.id} />
          ),
      )}
    </g>
  );
}

/** Draws what the layout engine returned, never scaled. Paint order: edges, groups, labels, nodes. The canvas is
 * one tab stop: arrows select, `Enter` opens, `Esc` clears. */
export function Diagram({ label, layout, view, faces, entities, focusId, selectedId, onSelect, onOpen, openTip }: DiagramProps) {
  const ref = useRef<HTMLDivElement>(null);
  const tones = useMemo(() => new Map(view.lines.map((l): [Id, Tone] => [l.id, l.tone])), [view.lines]);
  // Dimming is decided here only, from the layout's tones; `face.dimmed` overrides.
  const lit = useMemo(() => {
    const ids = new Set<Id>();
    if (selectedId !== null) {
      ids.add(selectedId);
      for (const l of view.lines) {
        if (l.a === selectedId) ids.add(l.b);
        if (l.b === selectedId) ids.add(l.a);
      }
      return ids;
    }
    const withLines = new Set<Id>();
    for (const l of view.lines) {
      withLines.add(l.a);
      withLines.add(l.b);
      if (l.tone !== "dimmed") {
        ids.add(l.a);
        ids.add(l.b);
      }
    }
    for (const n of layout.nodes) if (!withLines.has(n.id)) ids.add(n.id);
    return ids;
  }, [selectedId, view.lines, layout.nodes]);
  const stop = layout.nodes.find((n) => n.id === selectedId)?.id ?? layout.nodes.find((n) => n.id === focusId)?.id ?? layout.nodes[0]?.id;

  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === "Escape") {
      if (selectedId !== null) onSelect(null);
      return;
    }
    const on = (e.target as Element).closest<HTMLElement>("[data-node]")?.dataset.node;
    if (on === undefined) return;
    if (e.key === "Enter") {
      e.preventDefault();
      onOpen(on);
      return;
    }
    const dir = ARROWS[e.key as keyof typeof ARROWS];
    if (!dir) return;
    e.preventDefault();
    const next = nearestInDirection(layout, on, dir);
    if (next === null) return;
    onSelect(next);
    ref.current?.querySelectorAll<HTMLElement>("[data-node]").forEach((el) => {
      if (el.dataset.node === next) el.focus();
    });
  };

  return (
    <div className="ah-diagram" ref={ref} role="group" aria-label={label} style={{ width: layout.width, height: layout.height }} onKeyDown={onKeyDown}>
      <svg className="ah-diagram__edges" width={layout.width} height={layout.height} aria-hidden="true">
        {view.lines.map((l) => (
          <LineMark key={l.id} line={l} tone={l.tone} />
        ))}
      </svg>
      {layout.groups.map((g) => (
        <DiagramGroup
          key={g.id}
          id={g.id}
          box={g.box}
          titleBox={g.titleBox}
          title={faces.get(g.id)?.title ?? g.type}
          icon={g.titleBox.y < g.box.y && !faces.get(g.id)?.bare ? faces.get(g.id)?.icon : undefined}
          count={g.count}
          tail={faces.get(g.id)?.subtitle}
          // A plate on its frame's border cuts the name, never the count.
          titleWidth={g.titleBox.y < g.box.y ? g.titleBox.w : undefined}
          dimmed={faces.get(g.id)?.dimmed ?? !layout.nodes.some((n) => n.group === g.id && lit.has(n.id))}
        />
      ))}
      {view.labels.map((l) => (
        <EdgeLabel key={l.line} line={l.line} box={l.box} text={l.text} icon={ORIGIN_ICON[l.icon]} tone={l.tone ?? tones.get(l.line) ?? "strong"} {...(l.tip !== undefined ? { tip: l.tip } : {})} />
      ))}
      {layout.nodes.map((n) => {
        const entity = entities?.get(n.id);
        if (entity) {
          return (
            <EntityTable
              key={n.id}
              {...entity}
              flags={[...(entity.flags ?? []), ...(faces.get(n.id)?.marks ?? [])]}
              diffMark={faces.get(n.id)?.diff ?? n.diff}
              id={n.id}
              box={n.box}
              node
              selected={n.id === selectedId}
              dimmed={!lit.has(n.id)}
              tabIndex={n.id === stop ? 0 : -1}
              onClick={() => (n.id === selectedId ? onOpen(n.id) : onSelect(n.id))}
            />
          );
        }
        const face = faces.get(n.id) ?? unknownFace(n.id);
        return (
          <DiagramNode
            key={n.id}
            {...face}
            planned={face.planned || n.planned}
            diff={face.diff ?? n.diff}
            heat={face.heat ?? n.heat}
            dimmed={face.dimmed ?? !lit.has(n.id)}
            id={n.id}
            box={n.box}
            kind={n.kind}
            count={n.count}
            current={n.current}
            selected={n.id === selectedId}
            tabIndex={n.id === stop ? 0 : -1}
            onClick={() => (n.id === selectedId ? onOpen(n.id) : onSelect(n.id))}
            onOpen={() => onOpen(n.id)}
            openTip={openTip}
          />
        );
      })}
    </div>
  );
}

import { useEffect, useRef, type KeyboardEvent, type PointerEvent as ReactPointerEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx } from "../ui";

export interface MinimapNode {
  id?: string;
  x: number;
  y: number;
  width?: number;
  height?: number;
  selected?: boolean;
}

export interface MinimapProps {
  world: { width: number; height: number };
  viewport: { x: number; y: number; width: number; height: number };
  nodes: readonly MinimapNode[];
  onMove: (to: { x: number; y: number }) => void;
  width?: number;
}

const NODE_W = 160;
const NODE_H = 36;
const TENTH = 10;
/** The drawing starts inside the 1 px border, so pointer positions are measured from there. */
const BORDER = 1;

/** Hidden when everything fits. */
export function Minimap({ world, viewport, nodes, onMove, width = 160 }: MinimapProps) {
  const ref = useRef<HTMLButtonElement>(null);
  const stop = useRef<(() => void) | null>(null);
  useEffect(() => () => stop.current?.(), []);
  if (world.width <= viewport.width && world.height <= viewport.height) return null;

  const k = width / world.width;
  const height = Math.max(1, Math.round(world.height * k));
  const v = viewport;

  const centreOn = (cx: number, cy: number) => {
    const x = Math.max(0, Math.min(world.width - v.width, cx - v.width / 2));
    const y = Math.max(0, Math.min(world.height - v.height, cy - v.height / 2));
    onMove({ x: Math.round(x), y: Math.round(y) });
  };
  const at = (e: { clientX: number; clientY: number }) => {
    const r = ref.current?.getBoundingClientRect();
    if (r) centreOn((e.clientX - r.left - BORDER) / k, (e.clientY - r.top - BORDER) / k);
  };
  const onPointerDown = (e: ReactPointerEvent<HTMLButtonElement>) => {
    e.preventDefault();
    at(e);
    stop.current?.();
    const move = (ev: PointerEvent) => at(ev);
    const up = () => stop.current?.();
    stop.current = () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", up);
      stop.current = null;
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    const dx = e.key === "ArrowLeft" ? -1 : e.key === "ArrowRight" ? 1 : 0;
    const dy = e.key === "ArrowUp" ? -1 : e.key === "ArrowDown" ? 1 : 0;
    if (dx === 0 && dy === 0) return;
    e.preventDefault();
    centreOn(v.x + v.width / 2 + (dx * world.width) / TENTH, v.y + v.height / 2 + (dy * world.height) / TENTH);
  };

  return (
    <button type="button" ref={ref} className={cx("ah-minimap")} aria-label={t("diagram.minimap")} style={{ width: width + 2, height: height + 2 }} onPointerDown={onPointerDown} onKeyDown={onKeyDown}>
      <svg width={width} height={height} viewBox={`0 0 ${width} ${height}`} aria-hidden="true">
        {nodes.map((n, i) => (
          <rect
            key={n.id ?? i}
            className={cx("ah-minimap__node", n.selected && "ah-minimap__node--selected")}
            x={Math.round(n.x * k)}
            y={Math.round(n.y * k)}
            width={Math.max(2, Math.round((n.width ?? NODE_W) * k))}
            height={Math.max(2, Math.round((n.height ?? NODE_H) * k))}
            rx={1}
          />
        ))}
        <rect className="ah-minimap__view" x={Math.round(v.x * k) + 0.5} y={Math.round(v.y * k) + 0.5} width={Math.max(4, Math.round(v.width * k) - 1)} height={Math.max(4, Math.round(v.height * k) - 1)} rx={2} />
      </svg>
    </button>
  );
}

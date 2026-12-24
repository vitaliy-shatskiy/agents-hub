import type { ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { PaneHandle } from "./ResizeHandle";
import { useScreenSize, type ScreenKey } from "./layoutStore";
import { cx } from "./ui";
import "./layout.css";

/** Side column widths in px; both start at 300. */
export const sideLimits = { left: { min: 220, max: 480 }, right: { min: 260, max: 560 }, width: 300 } as const;
/** With the stripes and gaps it bounds what the side columns may take. */
export const centreMin = 480;
const chrome = 90;

export function sideRoom(side: "left" | "right") {
  const other = document.querySelector<HTMLElement>(`[data-side=${side === "left" ? "right" : "left"}]`);
  return window.innerWidth - chrome - centreMin - (other?.offsetWidth ?? 0);
}

/** Put the handle inside the column's box, which must be `position: relative`. */
export function useSideWidth(screen: ScreenKey, side: "left" | "right", collapsed?: boolean): [number, ReactNode] {
  const { min, max } = sideLimits[side];
  const [stored, setWidth, reset] = useScreenSize(screen, side, sideLimits.width, min, max);
  const width = stored ?? sideLimits.width;
  const handle = collapsed ? null : (
    <PaneHandle at={side === "left" ? "end" : "start"} size={width} min={min} max={max} room={() => sideRoom(side)} onSize={setWidth} onReset={reset} label={t(side === "left" ? "uiFrame.resizeLeft" : "uiFrame.resizeRight")} />
  );
  return [width, handle];
}

/** A collapsed column takes its own width, never more than the stored one (an open island left in it would shrink
 * it to one line), and has no handle. */
export function SideColumn({ screen, side, collapsed, className, children }: { screen: ScreenKey; side: "left" | "right"; collapsed?: boolean; className?: string; children: ReactNode }) {
  const [width, handle] = useSideWidth(screen, side, collapsed);
  return (
    <div className={cx("ah-side", className)} data-side={side} style={collapsed ? { maxWidth: width } : { width }}>
      {children}
      {handle}
    </div>
  );
}

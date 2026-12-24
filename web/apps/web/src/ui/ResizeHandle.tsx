import { useState, type KeyboardEvent, type PointerEvent as ReactPointerEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx } from "./ui";

export interface ResizeHandleProps {
  orientation: "vertical" | "horizontal";
  size: number;
  /** Read when a drag or a key starts (a pane sized by its content). */
  getSize?: () => number;
  min: number;
  /** `room()` may lower it, measured when a drag or a key starts. */
  max: number;
  room?: () => number;
  /** `live`: a step of a pointer drag; the drag's end calls once more without it. */
  onSize: (n: number, live?: boolean) => void;
  onReset?: () => void;
  /** -1 when the sized box lies after the handle (a right or bottom pane). */
  sign?: 1 | -1;
  label: string;
  tip?: string;
  className: string;
  draggingClass: string;
  step?: [number, number];
}

const clampTo = (n: number, min: number, max: number) => Math.round(Math.max(min, Math.min(Math.max(min, max), n)));

/** Sizes are whole pixels within `min` and `max`; a drag never collapses a pane. */
export function ResizeHandle(p: ResizeHandleProps) {
  const vertical = p.orientation === "vertical";
  const sign = p.sign ?? 1;
  const max = () => Math.min(p.max, p.room ? p.room() : p.max);
  const size = clampTo(p.size, p.min, p.max);
  const [dragging, setDragging] = useState(false);
  const [small, big] = p.step ?? [16, 64];

  function down(e: ReactPointerEvent<HTMLElement>) {
    if (e.button > 0) return;
    e.preventDefault();
    e.stopPropagation();
    const start = vertical ? e.clientX : e.clientY;
    const from = p.getSize ? clampTo(p.getSize(), p.min, p.max) : size;
    const top = max();
    const page = vertical ? "ah-resizing" : "ah-resizing-v";
    setDragging(true);
    document.documentElement.classList.add(page);
    let last: number | null = null;
    // A lost pointerup (Alt+Tab mid-drag) shows as a move with no button down, or a pointercancel: the drag ends
    // there.
    const move = (ev: PointerEvent) => {
      if (ev.buttons === 0) return up();
      last = clampTo(from + sign * ((vertical ? ev.clientX : ev.clientY) - start), p.min, top);
      p.onSize(last, true);
    };
    const up = () => {
      setDragging(false);
      document.documentElement.classList.remove(page);
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", up);
      window.removeEventListener("pointercancel", up);
      if (last !== null) p.onSize(last);
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
    window.addEventListener("pointercancel", up);
  }

  function key(e: KeyboardEvent<HTMLElement>) {
    const step = e.shiftKey ? big : small;
    const now = p.getSize ? clampTo(p.getSize(), p.min, p.max) : size;
    const less = vertical ? "ArrowLeft" : "ArrowUp";
    const more = vertical ? "ArrowRight" : "ArrowDown";
    let next: number | null = null;
    if (e.key === less) next = now - sign * step;
    else if (e.key === more) next = now + sign * step;
    else if (e.key === "Home") next = p.min;
    else if (e.key === "End") next = max();
    else if (e.key === "Enter") {
      e.preventDefault();
      e.stopPropagation();
      p.onReset?.();
      return;
    }
    if (next === null) return;
    e.preventDefault();
    e.stopPropagation();
    p.onSize(clampTo(next, p.min, max()));
  }

  return (
    <div
      className={cx(p.className, dragging && p.draggingClass)}
      role="separator"
      tabIndex={0}
      aria-orientation={vertical ? "vertical" : "horizontal"}
      aria-valuenow={size}
      aria-valuemin={p.min}
      aria-valuemax={p.max}
      aria-label={p.label}
      title={p.tip ?? t("uiFrame.resizeTip")}
      onPointerDown={down}
      onKeyDown={key}
      onClick={(e) => e.stopPropagation()}
      onDoubleClick={(e) => {
        e.stopPropagation();
        p.onReset?.();
      }}
    />
  );
}

export function PaneHandle(p: Omit<ResizeHandleProps, "className" | "draggingClass" | "orientation" | "sign"> & { at: "end" | "start" | "bottom" }) {
  const horizontal = p.at === "bottom";
  return (
    <ResizeHandle
      {...p}
      orientation={horizontal ? "horizontal" : "vertical"}
      sign={p.at === "start" ? -1 : 1}
      className={cx("ah-pane-handle", horizontal && "ah-pane-handle--h", `ah-pane-handle--at-${p.at}`)}
      draggingClass="ah-pane-handle--dragging"
    />
  );
}

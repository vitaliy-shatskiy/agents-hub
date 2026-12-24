import { useCallback, useRef, useState, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { ResizeHandle } from "./ResizeHandle";
import { useScreenSize, type ScreenKey } from "./layoutStore";
import { cx } from "./ui";

export interface SplitPaneProps {
  direction: "row" | "column";
  sized: "first" | "second";
  /** null: the sized pane has its content's height, at most `contentMax` of the split. */
  size: number | null;
  min: number;
  max: number;
  /** The other pane never gets smaller than this (default 120). */
  otherMin?: number;
  contentMax?: number;
  onSize: (n: number, live?: boolean) => void;
  onReset: () => void;
  label?: string;
  first: ReactNode;
  second: ReactNode;
}

/** No drag squeezes the other pane under `otherMin`. The caller keeps the size. */
export function SplitPane(p: SplitPaneProps) {
  const row = p.direction === "row";
  const otherMin = p.otherMin ?? 120;
  const [room, setRoom] = useState<number | null>(null);
  const el = useRef<HTMLDivElement | null>(null);
  const ro = useRef<ResizeObserver | null>(null);
  const root = useCallback(
    (node: HTMLDivElement | null) => {
      ro.current?.disconnect();
      ro.current = null;
      el.current = node;
      if (!node || typeof ResizeObserver === "undefined") return;
      const measure = () => setRoom(row ? node.clientWidth : node.clientHeight);
      ro.current = new ResizeObserver(measure);
      ro.current.observe(node);
    },
    [row],
  );
  const capOf = (r: number | null) => (r ? Math.max(p.min, Math.min(p.max, r - 5 - otherMin)) : p.max);
  const max = capOf(room);
  const sizedEl = useRef<HTMLDivElement>(null);
  const size = p.size === null ? null : Math.round(Math.max(p.min, Math.min(max, p.size)));
  const current = () => size ?? Math.round((row ? sizedEl.current?.offsetWidth : sizedEl.current?.offsetHeight) ?? p.min);

  const sizedStyle = () =>
    size === null ? { flex: "0 1 auto", ...(row ? { maxWidth: `${(p.contentMax ?? 1) * 100}%` } : { maxHeight: `${(p.contentMax ?? 1) * 100}%`, minHeight: p.min }) } : row ? { flex: "none", width: size } : { flex: "none", height: size };
  const paneStyle = (second: boolean) => (second !== (p.sized === "second") ? { flex: 1, minHeight: row ? undefined : otherMin } : sizedStyle());

  return (
    <div className={cx("ah-split", !row && "ah-split--column")} ref={root}>
      <div className={cx("ah-split__pane ah-split__pane--first", size === null && p.sized === "first" && "ah-split__pane--content")} style={paneStyle(false)} ref={p.sized === "first" ? sizedEl : undefined}>
        {p.first}
      </div>
      <ResizeHandle
        orientation={row ? "vertical" : "horizontal"}
        className="ah-split__handle"
        draggingClass="ah-split__handle--dragging"
        sign={p.sized === "second" ? -1 : 1}
        size={current()}
        getSize={current}
        min={p.min}
        max={max}
        room={() => capOf(el.current ? (row ? el.current.clientWidth : el.current.clientHeight) : null)}
        onSize={p.onSize}
        onReset={p.onReset}
        label={p.label ?? t("uiFrame.resize")}
      />
      <div className={cx("ah-split__pane ah-split__pane--second", size === null && p.sized === "second" && "ah-split__pane--content")} style={paneStyle(true)} ref={p.sized === "second" ? sizedEl : undefined}>
        {p.second}
      </div>
    </div>
  );
}

/** The tree on top, "Waiting for you" under it: by default Waiting takes its content, at most 62 % of the column. */
export function TreeOverInbox({ screen, tree, inbox }: { screen: ScreenKey; tree: ReactNode; inbox?: ReactNode }) {
  const [size, setSize, reset] = useScreenSize(screen, "inbox", null, 96, 4000);
  if (inbox == null) return <>{tree}</>;
  // 155 + the 5 px gap: the column less 160 px.
  return (
    <div className="ah-left-split">
      <SplitPane direction="column" sized="second" size={size} min={96} max={4000} otherMin={155} contentMax={0.62} onSize={setSize} onReset={reset} label={t("uiFrame.resizeWaiting")} first={tree} second={inbox} />
    </div>
  );
}

export function ActivitySplit({ screen, first, second }: { screen: ScreenKey; first: ReactNode; second: ReactNode }) {
  const [size, setSize, reset] = useScreenSize(screen, "split", 340, 120, 720);
  return <SplitPane direction="column" sized="second" size={size} min={120} max={720} otherMin={120} onSize={setSize} onReset={reset} label={t("uiFrame.resizeInspector")} first={first} second={second} />;
}

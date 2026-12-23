import { Fragment, useEffect, useRef, useState, type KeyboardEvent, type PointerEvent as ReactPointerEvent, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { DisplayStatus, Priority as PriorityLevel } from "@agentshub/core/tasks/vocab";
import { clearLayout, onLayoutReset, parseTableLayout, readLayout, writeLayout } from "./layoutStore";
import { ResizeHandle } from "./ResizeHandle";
import { OpenButton } from "./OpenButton";
import { cx, Icon } from "./ui";
import "./layout.css";
import { ProjectBadge } from "./ProjectBadge";
import { Priority, TaskStatus } from "./TaskStatus";
import { useAnnouncer, useArrivals, usePulses, type PulseState } from "./pulse";

export interface BoardCardData {
  id: string;
  code: string;
  color: number | null;
  work: boolean;
  title: string;
  priority: PriorityLevel;
  waiting: boolean;
  blockedBy: string | null;
  /** A `#n` suffix restarts it. */
  pulse?: PulseState | (string & {});
  /** This card becomes the dashed placeholder. It keeps the task's `id` while the real card sits in the other
   * column, so a placeholder is never selected, focused or dragged, and lookups skip `moved` cards. */
  moved?: string;
  unconfirmed?: boolean;
  /** Kept in place although it stopped matching: not counted in `total`, so "Show more (n left)" stays exact. */
  left?: boolean;
}

export interface BoardColumn {
  id: DisplayStatus;
  cards: BoardCardData[];
  /** The hub's count, never the cards loaded; `moved` and `left` cards are not in it. */
  total: number;
  collapsed: boolean;
  /** The hub is never asked for it: a dash with the reason, never 0. */
  excluded?: boolean;
}

export interface BoardCardProps extends BoardCardData {
  selected: boolean;
  active: boolean;
  dragging?: boolean;
  ghost?: boolean;
  tabIndex?: number;
  onSelect?: () => void;
  onOpen?: () => void;
  onKeyDown?: (e: KeyboardEvent<HTMLButtonElement>) => void;
  onPointerDown?: (e: ReactPointerEvent<HTMLElement>) => void;
  /** False inside a `Board`, which has one live region for all its cards. */
  announce?: boolean;
}

export function BoardCard(p: BoardCardProps) {
  const placeholder = !!p.moved;
  const selected = p.selected && !placeholder;
  const announce = p.announce !== false && !placeholder;
  const click = () => (selected ? p.onOpen?.() : p.onSelect?.());
  const ref = useRef<HTMLElement>(null);
  const [said, say] = useAnnouncer();
  const pulsing = usePulses(p.pulse && !placeholder ? { card: p.pulse } : undefined, "ah-bcard--", () => ref.current, {
    selected: selected ? ["card"] : [],
    onArrive: announce ? () => say(t("uiList.changedCard", { code: p.code })) : undefined,
  }).card;
  const label = t("uiFrame.card", { code: p.code, title: p.title });
  return (
    <article
      ref={ref}
      className={cx(
        "ah-bcard",
        selected && "ah-bcard--selected",
        selected && p.active && "ah-bcard--active",
        p.dragging && !placeholder && "ah-bcard--dragging",
        p.ghost && "ah-bcard--ghost",
        pulsing && `ah-bcard--${pulsing}`,
        placeholder && "ah-bcard--moved",
      )}
      data-card={p.ghost ? undefined : p.id}
      // The placeholder shares the card's id: select a card as [data-card="id"]:not([data-moved]).
      data-moved={placeholder ? "true" : undefined}
      data-openable={p.onOpen && !p.ghost && !placeholder ? "" : undefined}
      aria-label={`${label}${p.moved ? `, ${t("uiList.movedTo", { column: p.moved })}` : ""}`}
      aria-current={selected ? "true" : undefined}
      onPointerDown={placeholder ? undefined : p.onPointerDown}
    >
      <div className="ah-bcard__meta">
        <ProjectBadge color={p.color} code={p.code} work={p.work} unconfirmed={p.unconfirmed} short />
        <Priority value={p.priority} />
        {p.onOpen && !p.ghost && !placeholder && (
          // One click opens; the card itself needs a second one.
          <OpenButton className="ah-bcard__open" label={t("uiList.table.openRow", { id: p.code })} onOpen={() => p.onOpen?.()} />
        )}
      </div>
      <h4 className="ah-bcard__head">
        <button type="button" className="ah-bcard__title" title={p.title} tabIndex={placeholder ? -1 : p.tabIndex} onClick={p.ghost || placeholder ? undefined : click} onKeyDown={placeholder ? undefined : p.onKeyDown}>
          {p.title}
        </button>
      </h4>
      {(p.waiting || p.blockedBy) && (
        <div className="ah-bcard__foot">
          {p.waiting && <TaskStatus status="waiting" label={t("uiFrame.waitingForYou")} />}
          {p.blockedBy && (
            <span className="ah-bcard__blocked" title={t("uiFrame.blockedByTitle", { ids: p.blockedBy })}>
              <Icon name="lock" size={12} />
              <span>{t("uiFrame.blockedBy")}</span>
              <span className="ah-mono">{p.blockedBy}</span>
            </span>
          )}
        </div>
      )}
      {announce && (
        <span className="ah-visually-hidden" role="status" aria-live="polite">
          {said}
        </span>
      )}
      {p.moved && (
        <span className="ah-bcard__moved" aria-hidden="true" title={`${p.code} ${t("uiList.movedTo", { column: p.moved })}`}>
          <span className="ah-mono">{p.code}</span>
          <Icon name="arrow-right" size={12} />
          <span className="ah-bcard__moved-to">{p.moved}</span>
        </span>
      )}
    </article>
  );
}

export interface BoardProps {
  label: string;
  columns: BoardColumn[];
  selectedId: string | null;
  active: boolean;
  onSelect: (id: string) => void;
  onOpen: (id: string) => void;
  canDrop: (card: BoardCardData, to: DisplayStatus, from: DisplayStatus) => true | string;
  onMove: (card: BoardCardData, to: DisplayStatus, from: DisplayStatus) => void;
  onCollapse: (col: DisplayStatus, c: boolean) => void;
  onMore: (col: DisplayStatus) => void;
  /** Never drawn under the placeholder of a moved task, which has the same id. */
  noteFor?: (cardId: string) => ReactNode;
  /** Dragged column widths are kept per browser under this key; a column not dragged keeps the flex rule. */
  layoutKey?: string;
}

interface Drag {
  id: string;
  from: DisplayStatus;
  over: DisplayStatus | null;
  x: number;
  y: number;
  w: number;
}

/** A press becomes a drag only after this many pixels, so a click stays a click. */
const dragStart = 4;

/** A keyboard move waits for the task in its new column (a dialog or mutation may come first), then drops the
 * focus request. */
const focusWaitMs = 5_000;

const loaded = (col: BoardColumn) => col.cards.filter((x) => !x.moved && !x.left).length;

/** A board column the user sizes stays in this range (px). */
export const boardColumnMin = 190;
export const boardColumnMax = 480;

const countText = (n: number) => (n === 1 ? t("uiFrame.countOne") : t("uiFrame.countMany", { n }));

/** A drag starts after 4 px and does not change the selection; `Esc` cancels; only an allowed drop calls `onMove`. */
export function Board(p: BoardProps) {
  const root = useRef<HTMLDivElement>(null);
  const [drag, setDrag] = useState<Drag | null>(null);
  const [refused, setRefused] = useState<{ id: string; reason: string } | null>(null);
  const want = useRef<{ id: string; col?: DisplayStatus } | null>(null);
  const wantEnd = useRef<(() => void) | null>(null);
  const dragged = useRef(false);
  const [said, say] = useAnnouncer();
  const latest = useRef(p);
  latest.current = p;
  const cols = p.columns;
  const colEls = useRef(new Map<string, HTMLElement>());
  const [widths, setWidths] = useState<Record<string, number>>(() => (p.layoutKey ? (readLayout(p.layoutKey, parseTableLayout)?.widths ?? {}) : {}));
  useEffect(() => onLayoutReset((keys) => p.layoutKey !== undefined && keys.includes(p.layoutKey) && setWidths({})), [p.layoutKey]);
  // A stored width is clamped to the current limits.
  const widthOf = (id: string) => (widths[id] === undefined ? undefined : Math.max(boardColumnMin, Math.min(boardColumnMax, widths[id])));
  const setWidth = (id: string, n: number | null, live?: boolean) => {
    const next = { ...widths };
    if (n === null) delete next[id];
    else next[id] = n;
    setWidths(next);
    if (!p.layoutKey || live) return;
    if (Object.keys(next).length === 0) clearLayout(p.layoutKey);
    else writeLayout(p.layoutKey, { w: next });
  };

  // A moved task has two cards with one id; a lookup by id takes the real one.
  const where = (id: string) => {
    for (const [c, col] of cols.entries()) {
      const i = col.cards.findIndex((x) => x.id === id && !x.moved);
      if (i >= 0) return { card: col.cards[i]!, col, c, i };
    }
    return null;
  };
  const verdict = (card: BoardCardData, from: DisplayStatus, to: DisplayStatus | null): true | string | null => (to === null || to === from ? null : p.canDrop(card, to, from));

  // A focus request lasts until the real card is there (in its new column for a move), until `focusWaitMs`, or until
  // the user's next key or press.
  function forget() {
    want.current = null;
    wantEnd.current?.();
    wantEnd.current = null;
  }
  function ask(id: string, col?: DisplayStatus) {
    forget();
    want.current = { id, col };
    const timer = setTimeout(forget, focusWaitMs);
    window.addEventListener("keydown", forget, true);
    window.addEventListener("pointerdown", forget, true);
    wantEnd.current = () => {
      clearTimeout(timer);
      window.removeEventListener("keydown", forget, true);
      window.removeEventListener("pointerdown", forget, true);
    };
  }
  useEffect(() => forget, []);
  useEffect(() => {
    const w = want.current;
    if (w === null) return;
    const card = root.current?.querySelector<HTMLElement>(`[data-card="${CSS.escape(w.id)}"]:not([data-moved])`);
    if (w.col !== undefined && card?.closest("[data-column]")?.getAttribute("data-column") !== w.col) return;
    card?.querySelector<HTMLElement>(".ah-bcard__title")?.focus();
    forget();
  });

  const select = (id: string) => {
    ask(id);
    setRefused(null);
    p.onSelect(id);
  };

  function press(e: ReactPointerEvent<HTMLElement>, card: BoardCardData, from: DisplayStatus) {
    if (e.button !== 0) return;
    dragged.current = false;
    const rect = e.currentTarget.getBoundingClientRect();
    const grab = { x: e.clientX - rect.left, y: e.clientY - rect.top };
    const start = { x: e.clientX, y: e.clientY };
    let on = false;
    const columnAt = (ev: PointerEvent): DisplayStatus | null => {
      const under = (typeof document.elementFromPoint === "function" ? document.elementFromPoint(ev.clientX, ev.clientY) : null) ?? (ev.target as Element | null);
      const col = under?.closest?.("[data-column]");
      return col && root.current?.contains(col) ? (col.getAttribute("data-column") as DisplayStatus) : null;
    };
    const stop = () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", up);
      window.removeEventListener("pointercancel", stop);
      window.removeEventListener("keydown", key, true);
      setDrag(null);
    };
    function move(ev: PointerEvent) {
      if (!on && Math.hypot(ev.clientX - start.x, ev.clientY - start.y) < dragStart) return;
      on = true;
      dragged.current = true;
      setDrag({ id: card.id, from, over: columnAt(ev), x: ev.clientX - grab.x, y: ev.clientY - grab.y, w: rect.width });
    }
    function up(ev: PointerEvent) {
      const was = on;
      stop();
      if (!was) return;
      const to = columnAt(ev);
      const now = latest.current;
      const at = now.columns.flatMap((c) => c.cards.map((x) => ({ x, from: c.id }))).find((m) => m.x.id === card.id && !m.x.moved);
      if (!at || to === null || to === at.from) return;
      if (now.canDrop(at.x, to, at.from) === true) now.onMove(at.x, to, at.from);
    }
    function key(ev: globalThis.KeyboardEvent) {
      if (ev.key !== "Escape") return;
      ev.stopPropagation();
      ev.preventDefault();
      stop();
    }
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
    window.addEventListener("pointercancel", stop);
    window.addEventListener("keydown", key, true);
  }

  function onKey(e: KeyboardEvent<HTMLButtonElement>, card: BoardCardData, c: number, i: number) {
    setRefused(null);
    const k = e.key;
    if (k === "Enter") {
      e.preventDefault();
      p.onOpen(card.id);
      return;
    }
    const horizontal = k === "ArrowLeft" || k === "ArrowRight";
    if (k !== "ArrowUp" && k !== "ArrowDown" && !horizontal) return;
    e.preventDefault();
    const d = k === "ArrowRight" || k === "ArrowDown" ? 1 : -1;
    const col = cols[c]!;
    if (horizontal && e.ctrlKey && e.shiftKey) {
      const to = cols[c + d];
      if (!to) return;
      const v = verdict(card, col.id, to.id);
      if (v === true) {
        ask(card.id, to.id);
        p.onMove(card, to.id, col.id);
      } else if (v) setRefused({ id: card.id, reason: v });
      return;
    }
    if (!horizontal) {
      // A moved placeholder is not a stop: the keys pass over it.
      for (let j = i + d; j >= 0 && j < col.cards.length; j += d) {
        if (!col.cards[j]!.moved) {
          select(col.cards[j]!.id);
          return;
        }
      }
      return;
    }
    const row = col.cards.slice(0, i).filter((x) => !x.moved).length;
    for (let n = c + d; n >= 0 && n < cols.length; n += d) {
      const target = cols[n]!;
      const stops = target.cards.filter((x) => !x.moved);
      if (!target.collapsed && stops.length) {
        select(stops[Math.min(row, stops.length - 1)]!.id);
        return;
      }
    }
  }

  const at = p.selectedId === null ? null : where(p.selectedId);
  // The one tab stop is a card, by identity and never by id; with none on view the board itself is the stop.
  const stop = (at !== null && !at.col.collapsed ? at.card : null) ?? cols.flatMap((c) => (c.collapsed ? [] : c.cards)).find((x) => !x.moved) ?? null;
  const changed: Record<string, string> = {};
  for (const col of cols) for (const x of col.cards) if (x.pulse && !x.moved) changed[x.id] = String(x.pulse);
  useArrivals(changed, (ids) => say(t("uiList.changedCount", { n: ids.length })));
  const dragAt = drag ? where(drag.id) : null;
  const overCol = drag?.over ? (cols.find((c) => c.id === drag.over) ?? null) : null;
  const dragVerdict = dragAt && overCol ? verdict(dragAt.card, dragAt.col.id, overCol.id) : null;

  return (
    <div ref={root} className={cx("ah-board", drag && "ah-board--dragging", drag && typeof dragVerdict === "string" && "ah-board--refusing")} role="group" aria-label={p.label} tabIndex={stop === null ? 0 : undefined}>
      {cols.map((col, c) => {
        const status = t(`uiList.status.${col.id}`);
        const over = drag && drag.over === col.id && col.id !== drag.from ? (dragVerdict === true ? "ok" : "no") : null;
        return (
          <section
            key={col.id}
            ref={(el) => {
              if (el) colEls.current.set(col.id, el);
              else colEls.current.delete(col.id);
            }}
            className={cx("ah-bcol", col.collapsed && "ah-bcol--collapsed", over && `ah-bcol--drop-${over}`)}
            style={!col.collapsed && widthOf(col.id) ? { flex: "none", width: widthOf(col.id), minWidth: boardColumnMin, position: "relative" } : { position: "relative" }}
            data-column={col.id}
            aria-label={t("uiFrame.column", { status, count: col.excluded ? t("uiFrame.excludedCount") : countText(col.total) })}
          >
            {p.layoutKey && !col.collapsed && (
              <ResizeHandle
                orientation="vertical"
                className="ah-bcol__resize"
                draggingClass="ah-bcol--resizing-handle"
                size={widthOf(col.id) ?? colEls.current.get(col.id)?.offsetWidth ?? 240}
                min={boardColumnMin}
                max={boardColumnMax}
                onSize={(n, live) => setWidth(col.id, n, live)}
                onReset={() => setWidth(col.id, null)}
                label={t("uiList.table.resize", { name: status })}
                tip={t("uiFrame.boardResizeTip")}
                step={[16, 64]}
              />
            )}
            <header className="ah-bcol__head">
              <button
                type="button"
                className="ah-bcol__toggle"
                aria-expanded={!col.collapsed}
                aria-label={t(col.collapsed ? "uiFrame.expand" : "uiFrame.collapse", { name: status })}
                title={t(col.collapsed ? "uiFrame.expandTitle" : "uiFrame.collapseTitle")}
                onClick={() => p.onCollapse(col.id, !col.collapsed)}
              >
                <Icon name={col.collapsed ? "chevron-right" : "chevron-down"} />
              </button>
              <TaskStatus status={col.id} />
              <span className="ah-bcol__count" title={col.excluded ? t("uiFrame.excludedTitle") : countText(col.total)}>
                {col.excluded ? t("uiFrame.excludedMark") : col.total}
              </span>
            </header>
            {!col.collapsed && (
              <div className="ah-bcol__body">
                {col.cards.length === 0 && <span className="ah-bcol__empty">{t(col.excluded ? "uiFrame.excludedTitle" : "uiFrame.noTasks")}</span>}
                {col.cards.map((card, i) => (
                  <Fragment key={card.moved ? `moved:${card.id}` : card.id}>
                    <BoardCard
                      {...card}
                      selected={!card.moved && card.id === p.selectedId}
                      active={p.active}
                      dragging={!card.moved && drag?.id === card.id}
                      announce={false}
                      tabIndex={card === stop ? 0 : -1}
                      onSelect={() => {
                        if (dragged.current) dragged.current = false;
                        else select(card.id);
                      }}
                      onOpen={() => {
                        if (dragged.current) dragged.current = false;
                        else p.onOpen(card.id);
                      }}
                      onPointerDown={(e) => press(e, card, col.id)}
                      onKeyDown={(e) => onKey(e, card, c, i)}
                    />
                    {!card.moved && refused?.id === card.id && (
                      <div className="ah-bnote ah-bnote--no" role="status">
                        <Icon name="cancel" size={12} />
                        <span>{refused.reason}</span>
                      </div>
                    )}
                    {!card.moved && p.noteFor?.(card.id)}
                  </Fragment>
                ))}
                {col.total > loaded(col) && (
                  <button type="button" className="ah-btn ah-btn--sm ah-btn--ghost ah-btn--block" onClick={() => p.onMore(col.id)}>
                    {t("uiFrame.showMore", { n: col.total - loaded(col) })}
                  </button>
                )}
              </div>
            )}
          </section>
        );
      })}
      {drag && dragAt && (
        <div className="ah-bghost" style={{ left: drag.x, top: drag.y, width: drag.w }} aria-hidden="true">
          <BoardCard {...dragAt.card} selected={false} active={false} ghost announce={false} tabIndex={-1} />
          {dragVerdict === true && overCol && (
            <div className="ah-bnote ah-bnote--ok">
              <Icon name="arrow-right" size={12} />
              <span>{t("uiFrame.moveTo", { status: t(`uiList.status.${overCol.id}`) })}</span>
            </div>
          )}
          {typeof dragVerdict === "string" && (
            <div className="ah-bnote ah-bnote--no">
              <Icon name="cancel" size={12} />
              <span>{dragVerdict}</span>
            </div>
          )}
        </div>
      )}
      <span className="ah-visually-hidden" role="status" aria-live="polite">
        {said}
      </span>
    </div>
  );
}

import { useEffect, useLayoutEffect, useRef, useState, type KeyboardEvent, type MouseEvent, type PointerEvent as ReactPointerEvent, type ReactNode } from "react";
import { Button, MenuTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { Badge } from "./Chip";
import { ContextMenu, MenuBody, type MenuEntry, type MenuSpec } from "./ContextMenu";
import { clearLayout, emptyTableLayout, isEmptyTableLayout, onLayoutReset, orderByLayout, parseTableLayout, readLayout, serializeTableLayout, writeLayout, type TableLayout } from "./layoutStore";
import { OpenButton } from "./OpenButton";
import { cx, Icon } from "./ui";
import { pressedKey } from "./shortcut";
import { useAnnouncer, usePulses } from "./pulse";
import "./layout.css";

export interface Column<R> {
  key: string;
  label: string;
  kind?: "id" | "mono" | "num" | "meta";
  width?: number;
  grow?: boolean;
  strong?: boolean;
  sortable?: boolean;
  /** Leading locked columns keep their place and nothing goes before them. It can still be hidden. */
  locked?: boolean;
  always?: boolean;
  wrap?: boolean;
  defaultHidden?: boolean;
  /** Default 48 (56 for `id`) and 480. */
  minWidth?: number;
  maxWidth?: number;
  title?: string;
  render?: (row: R) => ReactNode;
}

export type SortState = { key: string; dir: "asc" | "desc" };
export type ColumnState = Record<string, "show" | "hide">;

export interface DataTableProps<R> {
  label: string;
  columns: Column<R>[];
  rows?: R[];
  groups?: { id: string; title: string; count: number; rows: R[] }[];
  rowKey: (r: R) => string;
  selectedId: string | null;
  onSelect: (id: string) => void;
  onOpen: (row: R) => void;
  active: boolean;
  sort?: SortState;
  onSort?: (s: SortState) => void;
  fixed?: boolean;
  /** Columns in `order` leave while the grow column would be narrower than `min`; `id`, `title` and `status` never
   * leave. */
  fit?: { order: string[]; min: number };
  columnState?: ColumnState;
  onColumnState?: (s: ColumnState) => void;
  multi?: { selected: Set<string>; onChange: (next: Set<string>) => void };
  rowClass?: (r: R) => string | undefined;
  /** `pulse` flashes and leaves a 2px edge, `trace` is the edge alone, `peak` holds the fill; a `#n` suffix
   * restarts. Reduced motion and selected or hovered rows take the edge only. */
  pulse?: Record<string, "pulse" | "peak" | "trace" | (string & {})>;
  outOfFilter?: readonly string[];
  outNote?: string | ((r: R) => string);
  hoverId?: string | null;
  /** Fires once within 5 rows of the end; again after more rows arrive. */
  onEndReached?: () => void;
  footer?: ReactNode;
  onContextMenu?: (row: R, at: { x: number; y: number }) => void;
  lines?: 1 | 2;
  /** Keeps column widths, order and visibility per browser under this key. */
  layoutKey?: string;
  columnMenu?: boolean;
  openButton?: boolean;
  openLabel?: (r: R) => string;
}

const neverHidden = new Set(["id", "title", "status"]);
const controls = "button, a, input, select, textarea, [role=menu], [role=separator]";
const menuWidth = 32;
const endWindow = 5;
/** A shorter move is a click (the sort). */
const dragSlop = 5;
const growMin = 160;
const minW = (c: { kind?: string; minWidth?: number }) => c.minWidth ?? (c.kind === "id" ? 56 : 48);
const maxW = (c: { maxWidth?: number }) => c.maxWidth ?? 480;
const clampN = (n: number, lo: number, hi: number) => Math.round(Math.max(lo, Math.min(Math.max(lo, hi), n)));
const pinned = (c: { always?: boolean; grow?: boolean }) => !!c.always || !!c.grow;
const menuKey = "__menu";

/** Hover never selects; the first click selects, a click on the selected row opens it (`Enter` too). */
export function DataTable<R>(p: DataTableProps<R>) {
  const { columns, rowKey, selectedId, onSelect, onOpen, multi } = p;
  const wrapRef = useRef<HTMLDivElement>(null);
  const rowEls = useRef(new Map<string, HTMLElement>());
  const anchor = useRef<string | null>(null);
  const firedAt = useRef(-1);
  const onEnd = useRef(p.onEndReached);
  onEnd.current = p.onEndReached;

  const [width, setWidth] = useState(0);
  const [layout, setLayout] = useState<TableLayout>(() => (p.layoutKey ? (readLayout(p.layoutKey, parseTableLayout) ?? emptyTableLayout) : emptyTableLayout));
  /** Values equal to the defaults are not kept, so "Reset columns" stays disabled. */
  const normal = (l: TableLayout, known = false): TableLayout => {
    const byKey = new Map(columns.map((c) => [c.key, c]));
    const widths: Record<string, number> = {};
    for (const [k, v] of Object.entries(l.widths)) {
      const c = byKey.get(k);
      if (c ? clampN(v, minW(c), maxW(c)) !== c.width : !known) widths[k] = v;
    }
    // An order naming a column not shown now still places it, so it is kept.
    const sameOrder = orderByLayout(columns, l.order).every((c, i) => c === columns[i]) && (known || l.order.every((k) => byKey.has(k)));
    const state = known ? Object.fromEntries(Object.entries(l.state).filter(([k]) => byKey.has(k))) : l.state;
    return { widths, order: sameOrder ? [] : l.order, state };
  };
  /** `live`: a step of a drag, kept in state only; the drag's end stores it. */
  const saveLayout = (raw: TableLayout, live = false) => {
    const next = normal(raw);
    setLayout(next);
    if (!p.layoutKey || live) return;
    if (isEmptyTableLayout(next)) clearLayout(p.layoutKey);
    else writeLayout(p.layoutKey, serializeTableLayout(next));
  };
  useEffect(() => onLayoutReset((keys) => p.layoutKey !== undefined && keys.includes(p.layoutKey) && setLayout(emptyTableLayout)), [p.layoutKey]);
  const [ownState, setOwnState] = useState<ColumnState>({});
  const state = p.columnState ?? (p.layoutKey ? layout.state : ownState);
  const setState = (next: ColumnState) => {
    if (!p.columnState) {
      if (p.layoutKey) saveLayout({ ...layout, state: next });
      else setOwnState(next);
    }
    p.onColumnState?.(next);
  };
  const hasMenu = p.onColumnState !== undefined || !!p.columnMenu || !!p.layoutKey;
  const hasEnd = hasMenu || !!p.openButton;
  const ordered = p.layoutKey ? orderByLayout(columns, layout.order) : columns;

  useLayoutEffect(() => {
    const el = wrapRef.current;
    if (!p.fit || !el) return;
    setWidth(el.clientWidth);
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver((entries) => setWidth(entries[0]?.contentRect.width || el.clientWidth));
    ro.observe(el);
    return () => ro.disconnect();
  }, [p.fit !== undefined]);

  // A stored "hide" of an `always` column is ignored.
  let shown = ordered.filter((c) => pinned(c) || (c.defaultHidden ? state[c.key] === "show" : state[c.key] !== "hide"));
  const widthOf = (c: Column<R>) => (c.grow ? 0 : layout.widths[c.key] !== undefined ? clampN(layout.widths[c.key]!, minW(c), maxW(c)) : (c.width ?? 0));
  const fixedWidth = (list: Column<R>[]) => list.reduce((sum, c) => sum + widthOf(c), hasEnd ? menuWidth : 0);
  const auto = new Set<string>();
  if (p.fit && width > 0) {
    let used = fixedWidth(shown);
    for (const key of p.fit.order) {
      if (width - used >= p.fit.min) break;
      const c = shown.find((x) => x.key === key);
      if (!c || c.grow || c.locked || neverHidden.has(key) || state[key] === "show") continue;
      used -= widthOf(c);
      auto.add(key);
    }
    shown = shown.filter((c) => !auto.has(c.key));
  }

  const [said, say] = useAnnouncer();
  const pulses = usePulses(p.pulse, "ah-row--", (id) => rowEls.current.get(id), {
    selected: [...(selectedId === null ? [] : [selectedId]), ...(multi ? [...multi.selected] : [])],
    onArrive: (arrived) => say(t("uiList.changedCount", { n: arrived.length })),
  });
  const outOf = new Set(p.outOfFilter ?? []);

  const flat = p.groups ? p.groups.flatMap((g) => g.rows) : (p.rows ?? []);
  const ids = flat.map(rowKey);
  const selectedIndex = selectedId === null ? -1 : ids.indexOf(selectedId);
  const tabStop = selectedIndex >= 0 ? selectedId : (ids[0] ?? null);

  const reach = () => {
    if (!onEnd.current || firedAt.current === ids.length) return;
    firedAt.current = ids.length;
    onEnd.current();
  };
  useEffect(() => {
    if (ids.length > 0 && selectedIndex >= ids.length - endWindow) reach();
  });
  useEffect(() => {
    const sentinel = rowEls.current.get(ids[Math.max(0, ids.length - endWindow)] ?? "");
    if (!sentinel || typeof IntersectionObserver === "undefined") return;
    const io = new IntersectionObserver((entries) => {
      if (entries.some((e) => e.isIntersecting)) reach();
    });
    io.observe(sentinel);
    return () => io.disconnect();
  }, [ids.length]);

  const go = (index: number) => {
    const id = ids[Math.max(0, Math.min(ids.length - 1, index))];
    if (id === undefined) return;
    onSelect(id);
    anchor.current = id;
    rowEls.current.get(id)?.focus();
  };
  const extend = (index: number) => {
    const id = ids[Math.max(0, Math.min(ids.length - 1, index))];
    if (id === undefined || !multi) return;
    const base = ids.indexOf(anchor.current ?? selectedId ?? id);
    const from = base < 0 ? ids.indexOf(id) : base;
    const to = ids.indexOf(id);
    multi.onChange(new Set(ids.slice(Math.min(from, to), Math.max(from, to) + 1)));
    if (anchor.current === null) anchor.current = ids[from] ?? id;
    onSelect(id);
    rowEls.current.get(id)?.focus();
  };
  const toggle = (id: string) => {
    if (!multi) return;
    const next = new Set(multi.selected);
    if (!next.delete(id)) next.add(id);
    multi.onChange(next);
  };
  const openMenuFor = (row: R, at: { x: number; y: number }) => {
    const id = rowKey(row);
    if (id !== selectedId) onSelect(id);
    p.onContextMenu?.(row, at);
  };

  const onKeyDown = (e: KeyboardEvent<HTMLTableElement>) => {
    const target = e.target as Element;
    if (!e.currentTarget.contains(target)) return; // A portal's event (a menu of a cell).
    if (target.closest("thead")) return;
    const control = target.closest(controls);
    if (control && e.currentTarget.contains(control)) return; // A control in a cell keeps its own keys.
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const key = pressedKey(e, ["j", "k"]) ?? e.key;
    if (multi && e.shiftKey && (key === "ArrowDown" || key === "ArrowUp" || key === "Home" || key === "End")) {
      extend(key === "ArrowDown" ? selectedIndex + 1 : key === "ArrowUp" ? (selectedIndex < 0 ? 0 : selectedIndex - 1) : key === "Home" ? 0 : ids.length - 1);
    } else if (key === "ArrowDown" || key === "j") go(selectedIndex + 1);
    else if (key === "ArrowUp" || key === "k") go(selectedIndex < 0 ? 0 : selectedIndex - 1);
    else if (key === "Home") go(0);
    else if (key === "End") go(ids.length - 1);
    else if (key === "Enter") {
      const row = flat[selectedIndex];
      if (row === undefined) return;
      onOpen(row);
    } else if (key === " " && multi) {
      if (selectedId !== null) toggle(selectedId);
    } else if ((key === "ContextMenu" || (key === "F10" && e.shiftKey)) && p.onContextMenu) {
      const row = flat[selectedIndex];
      const el = selectedId === null ? undefined : rowEls.current.get(selectedId);
      if (row === undefined || !el) return;
      const box = el.getBoundingClientRect();
      p.onContextMenu(row, { x: box.left, y: box.bottom });
    } else return;
    e.preventDefault();
  };

  const onRowClick = (e: MouseEvent<HTMLTableRowElement>, row: R) => {
    const target = e.target as Element;
    if (!e.currentTarget.contains(target)) return; // A portal's event (a menu of a cell).
    const id = rowKey(row);
    const control = target.closest(controls);
    if (control && e.currentTarget.contains(control)) {
      if (id !== selectedId) onSelect(id); // A click on a cell's control selects its row, never opens it.
      return;
    }
    if (multi && e.shiftKey) {
      const from = ids.indexOf(anchor.current ?? selectedId ?? id);
      const to = ids.indexOf(id);
      const [lo, hi] = from < 0 ? [to, to] : [Math.min(from, to), Math.max(from, to)];
      multi.onChange(new Set(ids.slice(lo, hi + 1)));
      if (id !== selectedId) onSelect(id);
      return;
    }
    if (multi && (e.ctrlKey || e.metaKey)) {
      toggle(id);
      anchor.current = id;
      if (id !== selectedId) onSelect(id);
      return;
    }
    if (multi && multi.selected.size > 0) multi.onChange(new Set());
    anchor.current = id;
    if (id === selectedId) onOpen(row);
    else onSelect(id);
  };

  const sortedBy = p.sort;
  const editable = !!p.layoutKey && !!p.fixed;
  let nLocked = 0;
  while (nLocked < ordered.length && ordered[nLocked]!.locked) nLocked++;
  // The shown locked columns are a prefix of `shown`; a hidden one leaves the next free to move.
  const lockedKeys = new Set(ordered.slice(0, nLocked).map((c) => c.key));
  const nLockedShown = shown.filter((c) => lockedKeys.has(c.key)).length;
  const changed = !isEmptyTableLayout(p.layoutKey ? normal(layout, true) : { ...emptyTableLayout, state });
  const columnItems: MenuSpec[] = [
    ...ordered.map((c): MenuEntry => {
      const always = pinned(c);
      return { id: c.key, label: c.label, checked: always || shown.includes(c), disabled: always, kbd: always ? t("uiList.table.always") : auto.has(c.key) ? t("uiList.table.noRoom") : undefined };
    }),
    { separator: true },
    { id: "__reset", label: t("uiList.table.reset"), icon: "undo", disabled: !changed },
  ];
  const pickColumn = (entry: MenuEntry) => {
    if (entry.id === "__reset") {
      if (p.layoutKey) {
        saveLayout(emptyTableLayout);
        p.onColumnState?.({});
      } else setState({});
    } else setState({ ...state, [entry.id]: entry.checked ? "hide" : "show" });
  };
  const span = shown.length + (hasEnd ? 1 : 0);

  const [resizing, setResizing] = useState<{ key: string; keys: boolean; from?: number } | null>(null);
  const [moving, setMoving] = useState<{ key: string; x: number; w: number; drop: number; label: string } | null>(null);
  const [headStopKey, setHeadStop] = useState<string | null>(null);
  const [menu, setMenu] = useState<{ key: string; x: number; y: number } | null>(null);
  const keepFocus = useRef(false);
  const swallow = useRef(false);
  const resizingKey = resizing?.key ?? null;
  const thOf = (k: string) => wrapRef.current?.querySelector<HTMLElement>(`th[data-col="${CSS.escape(k)}"]`) ?? null;
  const headFocus = (k: string) => window.setTimeout(() => thOf(k)?.querySelector<HTMLElement>(".ah-th__btn")?.focus(), 0);
  /** The widest `c` may get without a sideways scroll: the grow column's spare plus the columns the fit rule may
   * still drop. */
  const roomFor = (c: Column<R>) => {
    const wrapW = wrapRef.current?.clientWidth ?? 0;
    if (!p.fixed || wrapW === 0) return maxW(c);
    const least = p.fit ? p.fit.min : growMin;
    const leavable = p.fit ? shown.filter((x) => x !== c && p.fit!.order.includes(x.key) && !x.grow && !x.locked && !neverHidden.has(x.key) && state[x.key] !== "show") : [];
    const slack = wrapW - fixedWidth(shown) - least + leavable.reduce((s, x) => s + widthOf(x), 0);
    return Math.max(minW(c), Math.min(maxW(c), currentWidth(c) + slack));
  };
  const currentWidth = (c: Column<R>) => widthOf(c) || thOf(c.key)?.offsetWidth || 120;
  const setWidthOf = (c: Column<R>, n: number | null, top = maxW(c), live = false) => {
    const widths = { ...layout.widths };
    if (n === null) delete widths[c.key];
    else widths[c.key] = clampN(n, minW(c), top);
    saveLayout({ ...layout, widths }, live);
  };
  /** A DOM Range over the content, so a cut label counts whole. */
  const fitWidth = (c: Column<R>) => {
    const root = wrapRef.current;
    if (!root || typeof document.createRange !== "function") return;
    const range = document.createRange();
    if (typeof range.getBoundingClientRect !== "function") return;
    const wide = (el: Element) => {
      range.selectNodeContents(el);
      return Math.ceil(range.getBoundingClientRect().width);
    };
    let need = 0;
    const label = thOf(c.key)?.querySelector<HTMLElement>(".ah-th__label");
    if (label) need = wide(label) + (c.sortable && p.onSort ? 4 + 12 : 0) + 24;
    root.querySelectorAll(`td[data-col="${CSS.escape(c.key)}"]`).forEach((td) => {
      need = Math.max(need, wide(td) + 24 + 1);
    });
    setWidthOf(c, need, roomFor(c));
  };
  const resizeDown = (e: ReactPointerEvent<HTMLElement>, c: Column<R>) => {
    if (e.button !== 0) return;
    e.preventDefault();
    e.stopPropagation();
    const start = e.clientX;
    const from = currentWidth(c);
    const top = roomFor(c);
    setResizing({ key: c.key, keys: false });
    document.documentElement.classList.add("ah-resizing");
    // A lost pointerup (Alt+Tab mid-drag) shows as a move with no button down, or a pointercancel: the drag ends
    // there.
    let last: number | null = null;
    const move = (ev: PointerEvent) => {
      if (ev.buttons === 0) return up();
      last = from + ev.clientX - start;
      setLive.current(c, last, top, true);
    };
    const up = () => {
      setResizing(null);
      document.documentElement.classList.remove("ah-resizing");
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", up);
      window.removeEventListener("pointercancel", up);
      if (last !== null) setLive.current(c, last, top);
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
    window.addEventListener("pointercancel", up);
  };
  const setLive = useRef(setWidthOf);
  setLive.current = setWidthOf;
  const resizeKey = (e: KeyboardEvent<HTMLElement>, c: Column<R>) => {
    const w = currentWidth(c);
    const step = e.shiftKey ? 32 : 8;
    const top = roomFor(c);
    if (e.key === "ArrowLeft") setWidthOf(c, w - step, top);
    else if (e.key === "ArrowRight") setWidthOf(c, w + step, top);
    else if (e.key === "Home") setWidthOf(c, minW(c), top);
    else if (e.key === "End") setWidthOf(c, maxW(c), top);
    else if (e.key === "Enter" || e.key === "Tab") {
      setResizing(null);
      headFocus(c.key);
    } else if (e.key === "Escape") {
      setWidthOf(c, resizing?.from ?? null);
      setResizing(null);
      headFocus(c.key);
    } else return;
    e.preventDefault();
    e.stopPropagation();
  };

  const movableKeys = () => shown.slice(nLockedShown).map((c) => c.key);
  const applyMove = (k: string, toIndex: number) => {
    const keys = ordered.slice(nLocked).map((c) => c.key);
    const shownKeys = movableKeys();
    const from = shownKeys.indexOf(k);
    if (from < 0) return;
    const target = shownKeys.filter((x) => x !== k);
    target.splice(Math.max(0, Math.min(target.length, toIndex > from ? toIndex - 1 : toIndex)), 0, k);
    const rest = keys.filter((x) => x !== k);
    const before = target[target.indexOf(k) + 1];
    let at = before ? rest.indexOf(before) : rest.length;
    if (!before) {
      const prev = target[target.indexOf(k) - 1];
      at = prev ? rest.indexOf(prev) + 1 : 0;
    }
    rest.splice(at, 0, k);
    saveLayout({ ...layout, order: rest });
  };
  const headDown = (e: ReactPointerEvent<HTMLElement>, c: Column<R>, ci: number) => {
    if (e.button !== 0 || !editable || ci < nLockedShown) return;
    const x0 = e.clientX;
    const th = thOf(c.key);
    const root = wrapRef.current;
    if (!th || !root) return;
    const box = th.getBoundingClientRect();
    const wr = root.getBoundingClientRect();
    const grab = e.clientX - box.left;
    const lead = nLockedShown;
    let started = false;
    const heads = () => [...root.querySelectorAll<HTMLElement>("thead th[data-col]")];
    const at = (x: number) => {
      let best = lead;
      heads().forEach((h, i) => {
        if (i < lead) return;
        const r = h.getBoundingClientRect();
        if (x > r.left + r.width / 2) best = i + 1;
      });
      return best;
    };
    const move = (ev: PointerEvent) => {
      // A lost pointerup shows as a move with no button down: the move is dropped.
      if (ev.buttons === 0) return cancel();
      if (!started && Math.abs(ev.clientX - x0) < dragSlop) return;
      started = true;
      document.documentElement.classList.add("ah-moving");
      const ths = heads();
      const target = ths[at(ev.clientX)];
      const last = ths[ths.length - 1];
      const drop = target ? target.offsetLeft : last ? last.offsetLeft + last.offsetWidth : 0;
      setMoving({ key: c.key, x: ev.clientX - wr.left + root.scrollLeft - grab, w: box.width, drop, label: c.label });
    };
    const finish = () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", up);
      window.removeEventListener("pointercancel", cancel);
      window.removeEventListener("keydown", esc, true);
      document.documentElement.classList.remove("ah-moving");
      setMoving(null);
    };
    const cancel = () => {
      if (started) {
        swallow.current = true;
        window.setTimeout(() => (swallow.current = false), 0);
      }
      finish();
    };
    const up = (ev: PointerEvent) => {
      finish();
      if (!started) return;
      // The click that ends a move never sorts.
      swallow.current = true;
      window.setTimeout(() => (swallow.current = false), 0);
      applyMove(c.key, at(ev.clientX) - lead);
    };
    const esc = (ev: globalThis.KeyboardEvent) => {
      if (ev.key !== "Escape") return;
      ev.preventDefault();
      ev.stopPropagation();
      cancel();
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
    window.addEventListener("pointercancel", cancel);
    window.addEventListener("keydown", esc, true);
  };

  const menuCol = menu ? ordered.find((c) => c.key === menu.key) : undefined;
  const menuList: MenuSpec[] = [];
  if (menuCol) {
    const mi = shown.indexOf(menuCol);
    const mk = movableKeys();
    const pos = mk.indexOf(menuCol.key);
    if (menuCol.sortable && p.onSort)
      menuList.push(
        { id: "asc", label: t("uiList.table.sortAsc"), icon: "arrow-up", checked: sortedBy?.key === menuCol.key && sortedBy.dir === "asc" },
        { id: "desc", label: t("uiList.table.sortDesc"), icon: "arrow-down", checked: sortedBy?.key === menuCol.key && sortedBy.dir === "desc" },
        { separator: true },
      );
    if (editable && !menuCol.grow) menuList.push({ id: "fit", label: t("uiList.table.fit") }, { id: "resize", label: t("uiList.table.resizeColumn"), kbd: "← →" });
    if (editable && mi >= nLockedShown)
      menuList.push({ id: "left", label: t("uiList.table.moveLeft"), icon: "arrow-left", disabled: pos <= 0 }, { id: "right", label: t("uiList.table.moveRight"), icon: "arrow-right", disabled: pos < 0 || pos >= mk.length - 1 });
    if (hasMenu && !pinned(menuCol)) menuList.push({ separator: true }, { id: "hide", label: t("uiList.table.hide") });
    while (menuList.length > 0 && "separator" in menuList[menuList.length - 1]!) menuList.pop();
  }
  const pickMenu = (it: MenuEntry) => {
    const c = menuCol;
    if (!c) return;
    if (it.id === "asc" || it.id === "desc") p.onSort?.({ key: c.key, dir: it.id });
    else if (it.id === "fit") fitWidth(c);
    else if (it.id === "resize") {
      keepFocus.current = true;
      setResizing({ key: c.key, keys: true, from: layout.widths[c.key] });
      window.setTimeout(() => thOf(c.key)?.querySelector<HTMLElement>(".ah-th__resize")?.focus(), 0);
    } else if (it.id === "left" || it.id === "right") {
      const pos = movableKeys().indexOf(c.key);
      applyMove(c.key, it.id === "left" ? pos - 1 : pos + 2);
    } else if (it.id === "hide") setState({ ...state, [c.key]: "hide" });
  };
  const menuButton = () => wrapRef.current?.querySelector<HTMLElement>("th.ah-table__menu button") ?? null;
  const headKey = (e: KeyboardEvent<HTMLElement>, c: Column<R>, ci: number) => {
    if (e.key === "ArrowRight" || e.key === "ArrowLeft") {
      e.preventDefault();
      const next = shown[ci + (e.key === "ArrowRight" ? 1 : -1)];
      if (next) {
        setHeadStop(next.key);
        headFocus(next.key);
      } else if (e.key === "ArrowRight" && hasMenu) {
        setHeadStop(menuKey);
        window.setTimeout(() => menuButton()?.focus(), 0);
      }
    } else if ((e.key === "F10" && e.shiftKey) || e.key === "ContextMenu") {
      e.preventDefault();
      const r = e.currentTarget.getBoundingClientRect();
      setMenu({ key: c.key, x: Math.round(r.left), y: Math.round(r.bottom + 2) });
    }
  };
  const headStop = headStopKey && ((headStopKey === menuKey && hasMenu) || shown.some((c) => c.key === headStopKey)) ? headStopKey : (shown[0]?.key ?? null);
  const menuKeyDown = (e: KeyboardEvent<HTMLElement>) => {
    const last = shown[shown.length - 1];
    if (e.key !== "ArrowLeft" || !last) return;
    e.preventDefault();
    setHeadStop(last.key);
    headFocus(last.key);
  };

  const cellClass = (c: Column<R>) => cx(c.kind && `ah-cell--${c.kind}`, c.grow && "ah-cell--grow", c.strong && "ah-cell--strong", c.wrap && "ah-cell--wrap") || undefined;
  const renderGroup = (rows: R[], key: string, title?: string, count?: number) => (
    <tbody key={key}>
      {title !== undefined && (
        <tr className="ah-table__group">
          <th colSpan={span} scope="colgroup">
            {title}
            <Badge>{count ?? rows.length}</Badge>
          </th>
        </tr>
      )}
      {rows.map((r) => {
        const id = rowKey(r);
        const selected = id === selectedId || (multi?.selected.has(id) ?? false);
        const pulsing = pulses[id];
        const out = outOf.has(id);
        const note = out && p.outNote !== undefined ? (typeof p.outNote === "function" ? p.outNote(r) : p.outNote) : undefined;
        return (
          <tr
            key={id}
            ref={(el) => {
              if (el) rowEls.current.set(id, el);
              else rowEls.current.delete(id);
            }}
            data-row={id}
            className={cx(p.rowClass?.(r), pulsing && `ah-row--${pulsing}`, out && "ah-row--out", p.hoverId != null && p.hoverId === id && "ah-row--hover") || undefined}
            title={note}
            aria-description={note}
            aria-selected={selected}
            tabIndex={id === tabStop ? 0 : -1}
            onClick={(e) => onRowClick(e, r)}
            onContextMenu={
              p.onContextMenu
                ? (e) => {
                    if (!e.currentTarget.contains(e.target as Node)) return;
                    e.preventDefault();
                    openMenuFor(r, { x: e.clientX, y: e.clientY });
                  }
                : undefined
            }
          >
            {shown.map((c) => {
              const value = c.render ? c.render(r) : String((r as Record<string, unknown>)[c.key] ?? "");
              return (
                <td key={c.key} data-col={c.key} className={cx(cellClass(c), resizingKey === c.key && "ah-col--resizing", moving?.key === c.key && "ah-col--moving") || undefined}>
                  {c.wrap ? <span className="ah-clamp">{value}</span> : value}
                </td>
              );
            })}
            {hasEnd && (
              <td className="ah-table__end">
                {p.openButton && (
                  <OpenButton
                    label={t("uiList.table.openRow", { id: p.openLabel ? p.openLabel(r) : rowKey(r) })}
                    onOpen={() => {
                      const id = rowKey(r);
                      if (id !== selectedId) onSelect(id);
                      onOpen(r);
                    }}
                  />
                )}
              </td>
            )}
          </tr>
        );
      })}
    </tbody>
  );

  return (
    <div className="ah-table-wrap" ref={wrapRef}>
      <div className="ah-visually-hidden" role="status" aria-live="polite">
        {said}
      </div>
      <table
        className={cx("ah-table", p.fixed && "ah-table--fixed", p.active && "ah-table--active", p.lines === 2 && "ah-table--two", resizing && !resizing.keys && "ah-table--resizing", moving && "ah-table--moving")}
        role="grid"
        aria-label={p.label}
        aria-multiselectable={multi ? true : undefined}
        onKeyDown={onKeyDown}
        style={p.fixed ? { minWidth: fixedWidth(shown) + (p.fit ? Math.min(p.fit.min, growMin) : growMin) } : undefined}
      >
        <thead>
          <tr>
            {shown.map((c, ci) => {
              const dir = sortedBy?.key === c.key ? sortedBy.dir : null;
              const w = c.grow ? 0 : widthOf(c);
              const sorts = !!c.sortable && !!p.onSort;
              const canMove = editable && ci >= nLockedShown;
              return (
                <th
                  key={c.key}
                  data-col={c.key}
                  scope="col"
                  className={cx(c.kind === "num" && "ah-cell--num", canMove && "ah-th--movable", resizingKey === c.key && "ah-col--resizing", moving?.key === c.key && "ah-col--moving") || undefined}
                  style={w ? { width: w } : undefined}
                  aria-sort={dir ? (dir === "asc" ? "ascending" : "descending") : undefined}
                  onContextMenu={(e) => {
                    e.preventDefault();
                    setMenu({ key: c.key, x: e.clientX, y: e.clientY });
                  }}
                >
                  <div className="ah-th">
                    <button
                      type="button"
                      className={cx("ah-th__btn", sorts ? "ah-table__sort" : "ah-table__head")}
                      tabIndex={c.key === headStop ? 0 : -1}
                      title={c.title ?? c.label}
                      aria-haspopup="menu"
                      onClick={() => {
                        if (swallow.current) return;
                        setHeadStop(c.key);
                        if (sorts) p.onSort?.({ key: c.key, dir: dir === "asc" ? "desc" : "asc" });
                      }}
                      onPointerDown={(e) => headDown(e, c, ci)}
                      onKeyDown={(e) => headKey(e, c, ci)}
                    >
                      <span className="ah-th__label">{c.label}</span>
                      {sorts && <Icon name={dir ? (dir === "asc" ? "arrow-up" : "arrow-down") : "unfold-more"} size={12} />}
                    </button>
                    {editable && !c.grow && (
                      <span
                        className={cx("ah-th__resize", resizingKey === c.key && "ah-th__resize--on")}
                        role="separator"
                        aria-orientation="vertical"
                        aria-label={t("uiList.table.resize", { name: c.label })}
                        aria-valuenow={currentWidth(c)}
                        aria-valuemin={minW(c)}
                        aria-valuemax={maxW(c)}
                        tabIndex={resizing?.keys && resizing.key === c.key ? 0 : -1}
                        title={t("uiList.table.resizeTip")}
                        onPointerDown={(e) => resizeDown(e, c)}
                        onClick={(e) => e.stopPropagation()}
                        onDoubleClick={(e) => {
                          e.stopPropagation();
                          fitWidth(c);
                        }}
                        onKeyDown={(e) => resizeKey(e, c)}
                        onBlur={() => resizing?.keys && resizing.key === c.key && setResizing(null)}
                      />
                    )}
                  </div>
                </th>
              );
            })}
            {hasEnd && (
              <th className="ah-table__menu" style={{ width: menuWidth }}>
                {hasMenu && (
                  <MenuTrigger>
                    <Button
                      className="ah-btn ah-btn--ghost ah-btn--sm ah-btn--icon"
                      aria-label={t("uiList.table.columns")}
                      // A column the fit hid leaves no other trace, so the button counts and names them.
                      data-tip={auto.size > 0 ? t("uiList.table.hiddenNoRoom", { names: [...auto].map((k) => columns.find((c) => c.key === k)!.label).join(", ") }) : undefined}
                      excludeFromTabOrder={headStop !== menuKey}
                      onFocus={() => setHeadStop(menuKey)}
                      onKeyDown={menuKeyDown}
                    >
                      <Icon name="more-options" />
                      {auto.size > 0 && <span className="ah-badge ah-table__hidden">{auto.size}</span>}
                    </Button>
                    <Popover className="ah-overlay" placement="bottom end" offset={4}>
                      <MenuBody items={columnItems} label={t("uiList.table.columns")} mode="check" onPick={pickColumn} />
                    </Popover>
                  </MenuTrigger>
                )}
              </th>
            )}
          </tr>
        </thead>
        {p.groups ? p.groups.map((g) => renderGroup(g.rows, g.id, g.title, g.count)) : renderGroup(p.rows ?? [], "_")}
        {flat.length === 0 && (
          <tbody>
            <tr>
              <td colSpan={span} className="ah-empty">
                {t("uiList.table.empty")}
              </td>
            </tr>
          </tbody>
        )}
        {p.footer !== undefined && (
          <tfoot>
            <tr>
              <td colSpan={span} className="ah-cell--meta">
                {p.footer}
              </td>
            </tr>
          </tfoot>
        )}
      </table>
      {moving && (
        <div className="ah-table__ghost" style={{ left: moving.x, width: moving.w, top: wrapRef.current?.scrollTop ?? 0 }} aria-hidden="true">
          {moving.label}
        </div>
      )}
      {moving && <div className="ah-table__drop" style={{ left: moving.drop - 1, top: wrapRef.current?.scrollTop ?? 0, bottom: "auto", height: wrapRef.current?.clientHeight ?? undefined }} aria-hidden="true" />}
      {menu && menuList.length > 0 && (
        <ContextMenu
          x={menu.x}
          y={menu.y}
          items={menuList}
          onSelect={pickMenu}
          onClose={() => {
            const k = menu.key;
            setMenu(null);
            if (!keepFocus.current) headFocus(k);
            keepFocus.current = false;
          }}
          label={t("uiList.table.columnMenu", { name: menuCol?.label ?? "" })}
        />
      )}
    </div>
  );
}

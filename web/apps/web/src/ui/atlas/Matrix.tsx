import { isValidElement, useLayoutEffect, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Icon, cx } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export type MatrixTone = "warning" | "error";

export interface MatrixCellProps {
  value?: ReactNode;
  heat?: 1 | 2 | 3 | 4 | 5;
  empty?: boolean;
  icon?: IconName;
  /** Always with an icon. */
  tone?: MatrixTone;
  state?: "built" | "planned";
  diff?: "added" | "removed" | "changed";
  selected?: boolean;
  dimmed?: boolean;
  label?: string;
  title?: string;
  onClick?: () => void;
  className?: string;
}

export interface MatrixHeader {
  label: ReactNode;
  title?: string;
  /** The whole name when the label is cut: the accessible name. */
  name?: string;
  note?: ReactNode;
  end?: ReactNode;
  tone?: MatrixTone;
  planned?: boolean;
}

export interface MatrixCellSpec extends MatrixCellProps {
  inert?: boolean;
}

export interface MatrixProps {
  rows: ReadonlyArray<string | MatrixHeader>;
  cols: ReadonlyArray<string | MatrixHeader>;
  cell?: (row: string | MatrixHeader, col: string | MatrixHeader, rowIndex: number, colIndex: number) => MatrixCellSpec | null;
  selected?: { row?: number; col?: number } | null;
  onCellClick?: (rowIndex: number, colIndex: number) => void;
  onRowClick?: (rowIndex: number) => void;
  onColClick?: (colIndex: number) => void;
  sticky?: boolean;
  colHeaders?: "horizontal" | "vertical";
  corner?: ReactNode;
  touch?: boolean;
  label: string;
  className?: string;
}

const head = (x: string | MatrixHeader): MatrixHeader => (typeof x === "object" && x !== null && !isValidElement(x) ? x : { label: x });
const nameOf = (x: string | MatrixHeader): string => {
  const h = head(x);
  return typeof h.label === "string" ? h.label : (h.title ?? "");
};

interface MatrixCellInternals {
  role?: string;
  tabIndex?: number;
  at?: string;
}

export function MatrixCell(p: MatrixCellProps & MatrixCellInternals) {
  const cls = cx(
    "ah-cell",
    p.heat && `ah-cell--heat-${p.heat}`,
    p.empty && "ah-cell--empty",
    p.tone && `ah-cell--${p.tone}`,
    p.state === "planned" && "ah-cell--planned",
    p.diff && `ah-cell--${p.diff}`,
    p.selected && "ah-cell--selected",
    p.dimmed && "ah-cell--dimmed",
    p.className,
  );
  const body = p.icon ? <Icon name={p.icon} size={12} /> : (p.value ?? (p.empty ? "·" : ""));
  return p.onClick ? (
    <button type="button" className={cls} onClick={p.onClick} title={p.title} aria-label={p.label} aria-pressed={p.selected ?? undefined} role={p.role} tabIndex={p.tabIndex} data-cell={p.at}>
      {body}
    </button>
  ) : (
    <span className={cls} title={p.title} aria-label={p.label} role={p.role} data-cell={p.at}>
      {body}
    </span>
  );
}

const STEP = { ArrowUp: [-1, 0], ArrowDown: [1, 0], ArrowLeft: [0, -1], ArrowRight: [0, 1] } as const;

/** With `onCellClick` the cells are one tab stop, and the headers that take a click are one more. */
export function Matrix({ rows, cols, cell, selected, onCellClick, onRowClick, onColClick, sticky, colHeaders, corner, touch, label, className }: MatrixProps) {
  // No cap: the screen narrows what it hands over.
  const vertical = colHeaders === "vertical";
  const sel = selected ?? null;
  const ref = useRef<HTMLDivElement>(null);
  const colKey = cols
    .map((c) => {
      const note = head(c).note;
      return `${nameOf(c)}|${typeof note === "string" ? note : ""}`;
    })
    .join(",");

  // Vertical headers can end on a fraction of a pixel: the header row is rounded up so cells sit on whole pixels,
  // measured once fonts are in.
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el || !vertical) return undefined;
    let live = true;
    const measure = () => {
      if (!live) return;
      el.style.gridTemplateRows = "";
      let max = 0;
      el.querySelectorAll(".ah-matrix__col").forEach((c) => {
        max = Math.max(max, c.getBoundingClientRect().height);
      });
      if (max) el.style.gridTemplateRows = `${Math.ceil(max)}px`;
    };
    measure();
    void document.fonts?.ready.then(measure);
    return () => {
      live = false;
    };
  }, [vertical, colKey]);

  const spec = (i: number, j: number): MatrixCellSpec => cell?.(rows[i]!, cols[j]!, i, j) ?? { empty: true };
  const live = (i: number, j: number) => !spec(i, j).inert;
  const stop = ((): string | null => {
    if (!onCellClick) return null;
    if (sel?.row !== undefined && sel.col !== undefined && sel.row < rows.length && sel.col < cols.length && live(sel.row, sel.col)) return `${sel.row},${sel.col}`;
    for (let i = 0; i < rows.length; i++) for (let j = 0; j < cols.length; j++) if (live(i, j)) return `${i},${j}`;
    return null;
  })();

  const [headAt, setHeadAt] = useState<string | null>(null);
  const headOk = (at: string | null): at is string => {
    if (at === null) return false;
    const [axis, n] = at.split(",") as [string, string];
    return axis === "col" ? !!onColClick && Number(n) < cols.length : !!onRowClick && Number(n) < rows.length;
  };
  const selectedHead = sel === null ? null : sel.row !== undefined && sel.col === undefined ? `row,${sel.row}` : sel.col !== undefined && sel.row === undefined ? `col,${sel.col}` : null;
  const headStop = [headAt, selectedHead, "col,0", "row,0"].find(headOk) ?? null;

  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    const step = STEP[e.key as keyof typeof STEP];
    const head = (e.target as Element).closest<HTMLElement>("[data-head]")?.dataset.head;
    if (head !== undefined && step) {
      const [axis, n] = head.split(",") as [string, string];
      const next = axis === "col" ? (step[1] !== 0 ? `col,${Number(n) + step[1]}` : step[0] === 1 ? "row,0" : null) : step[0] !== 0 ? (Number(n) + step[0] < 0 ? "col,0" : `row,${Number(n) + step[0]}`) : null;
      if (!headOk(next) || next.includes("-")) return;
      e.preventDefault();
      ref.current?.querySelector<HTMLElement>(`[data-head="${next}"]`)?.focus();
      return;
    }
    const at = (e.target as Element).closest<HTMLElement>("[data-cell]")?.dataset.cell;
    if (!onCellClick || !step || !at) return;
    e.preventDefault();
    const [r, c] = at.split(",").map(Number) as [number, number];
    let i = r + step[0];
    let j = c + step[1];
    while (i >= 0 && i < rows.length && j >= 0 && j < cols.length && !live(i, j)) {
      i += step[0];
      j += step[1];
    }
    if (i < 0 || i >= rows.length || j < 0 || j >= cols.length) return;
    onCellClick(i, j);
    ref.current?.querySelector<HTMLElement>(`[data-cell="${i},${j}"]`)?.focus();
  };

  const header = (x: string | MatrixHeader, i: number, isCol: boolean) => {
    const h = head(x);
    const on = sel !== null && (isCol ? sel.col === i && sel.row === undefined : sel.row === i && sel.col === undefined);
    const click = isCol ? onColClick : onRowClick;
    const cls = cx(isCol ? "ah-matrix__col" : "ah-matrix__row", h.tone && `ah-matrix__head--${h.tone}`, h.planned && "ah-matrix__head--planned", on && "ah-matrix__head--selected", click && "ah-matrix__head--btn");
    const kids = (
      <>
        <span className="ah-matrix__text">{h.label}</span>
        {h.note ? <span className="ah-matrix__note">{h.note}</span> : null}
        {h.end ? <span className="ah-matrix__end">{h.end}</span> : null}
      </>
    );
    const role = isCol ? "columnheader" : "rowheader";
    const at = `${isCol ? "col" : "row"},${i}`;
    return click ? (
      <button key={i} type="button" className={cls} role={role} title={h.title} aria-label={h.name} aria-pressed={on} data-head={at} tabIndex={headStop === at ? 0 : -1} onFocus={() => setHeadAt(at)} onClick={() => click(i)}>
        {kids}
      </button>
    ) : (
      <span key={i} className={cls} role={role} title={h.title} aria-label={h.name}>
        {kids}
      </span>
    );
  };

  return (
    <div
      className={cx("ah-matrix", sticky && "ah-matrix--sticky", vertical && "ah-matrix--vcols", touch && "ah-matrix--touch", className)}
      role="table"
      aria-label={label}
      ref={ref}
      onKeyDown={onKeyDown}
      style={{ gridTemplateColumns: `${sticky || vertical ? "max-content" : "auto"} repeat(${cols.length}, ${vertical ? "var(--size-row-table)" : "minmax(var(--size-row-table), auto)"})` }}
    >
      <div role="row" style={{ display: "contents" }}>
        <span role="cell" className="ah-matrix__corner">
          {corner}
        </span>
        {cols.map((c, j) => header(c, j, true))}
      </div>
      {rows.map((r, i) => (
        <div key={i} role="row" style={{ display: "contents" }}>
          {header(r, i, false)}
          {cols.map((c, j) => {
            const s = spec(i, j);
            const on = sel !== null && sel.row === i && sel.col === j;
            const keep = sel === null || on || (sel.row === undefined ? sel.col === j : sel.col === undefined ? sel.row === i : sel.row === i || sel.col === j);
            const { inert, ...props } = s;
            const click = onCellClick && !inert ? () => onCellClick(i, j) : undefined;
            const tone = props.tone ? t(`uiAtlasDiagrams.matrix.${props.tone}`) : null;
            const text = typeof props.value === "string" || typeof props.value === "number" ? String(props.value) : null;
            // With no value the tone says what the icon means, else the cell is marked or empty.
            const value = text ?? tone ?? (props.icon ? t("uiAtlasDiagrams.matrix.marked") : t("uiAtlasDiagrams.matrix.none"));
            return (
              <MatrixCell
                key={j}
                role="cell"
                {...props}
                at={`${i},${j}`}
                selected={onCellClick ? on : props.selected}
                dimmed={props.dimmed || (keep ? undefined : true)}
                label={props.label ?? t("uiAtlasDiagrams.matrix.cellName", { row: nameOf(r), col: nameOf(c), value: text !== null && tone ? `${value}, ${tone}` : value })}
                onClick={click}
                tabIndex={click ? (stop === `${i},${j}` ? 0 : -1) : undefined}
              />
            );
          })}
        </div>
      ))}
    </div>
  );
}

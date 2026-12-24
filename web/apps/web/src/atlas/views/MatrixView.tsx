import { useEffect, useMemo, useRef, type ReactNode } from "react";
import { atlasFooter } from "@agentshub/core/atlas/footer";
import { deriveMatrix, matrixFooterExtra, type MatrixView as MatrixModel } from "@agentshub/core/atlas/matrix";
import { changedView, nothingDrawn, put, type AtlasDrawn, type ViewWrite } from "@agentshub/core/atlas/selection";
import { cardCounts } from "@agentshub/core/atlas/units";
import type { ViewUrl } from "@agentshub/core/atlas/url";
import { t } from "@agentshub/core/i18n/t";
import { Matrix, type MatrixCellSpec, type MatrixHeader } from "../../ui/atlas/Matrix";
import { Chip } from "../../ui/Chip";
import { Legend, type LegendItem } from "../../ui/diagram/Legend";
import { EmptyState } from "../../ui/EmptyState";
import { SegmentedControl } from "../../ui/SegmentedControl";
import { grouped, plural } from "../atlasText";
import type { AtlasCanvasProps } from "../types";
import { useToolbar } from "./canvasStage";
import { useDrawn, useOnUrl, useSlot } from "./viewHooks";
import type { IconName } from "@agentshub/core/icons";

type Mode = MatrixModel["mode"];
type Kind = MatrixModel["cells"][number]["kind"];

/** A long name keeps its end: the last segments tell projects apart. */
export const headCut = 34;
const cut = (s: string) => (s.length > headCut ? `...${s.slice(-(headCut - 3))}` : s);

const cellLook: Readonly<Record<Kind, { icon: IconName; tone?: "error" | "warning" }>> = {
  direct: { icon: "checkmark" },
  tests: { icon: "unrelated" },
  transitive: { icon: "arrow-right" },
  cycle: { icon: "update", tone: "error" },
  conflict: { icon: "warning", tone: "warning" },
};
const chipLook = { cycles: { icon: "update", tone: "error" }, conflicts: { icon: "warning", tone: "warning" } } as const;

function legendOf(mode: Mode): LegendItem[] {
  const row = (k: Kind, icon: IconName = cellLook[k].icon, color?: string): LegendItem => ({ kind: "icon", icon, ...(color ? { color } : {}), label: t(`atlasTables.matrix.legend.${k}`) });
  return mode === "packages"
    ? [row("direct"), row("transitive", "unrelated"), row("conflict", cellLook.conflict.icon, "var(--warning)")]
    : [row("direct"), row("transitive"), row("tests"), row("cycle", cellLook.cycle.icon, "var(--error-text)")];
}

/** Selection is by node ref: two projects may share a name. Clicking the drawn selection clears it. */
export function picked(url: ViewUrl, now: { row: string | null; col: string | null } | null, row: string | null, col: string | null): ViewWrite {
  const same = now !== null && now.row === row && now.col === col;
  return put(url, { row: same ? null : row, col: same ? null : col });
}

export function MatrixView(p: AtlasCanvasProps) {
  const { url, set } = p;
  const onUrl = useOnUrl(p);
  const hide = url.hide.join(",");
  const m = useMemo(() => deriveMatrix(set, url), [set, url.path[0], url.only, hide]);
  useSlot(
    p.onFilters,
    useMemo(() => ({ groups: [{ id: "kinds", title: { key: "atlasTables.matrix.kinds" as const, args: {} }, key: "hide" as const, rows: m.kinds }] }), [m]),
  );
  const cellOf = useMemo(() => new Map(m.cells.map((c) => [`${c.row}|${c.col}`, c])), [m]);
  const kindOf = useMemo(() => new Map(m.cells.map((c) => [`${c.row}|${c.col}`, c.kind])), [m]);

  const footer = useMemo(() => atlasFooter("matrix", null, matrixFooterExtra(m), null, set.server, cardCounts("matrix", set)), [m, set]);
  const sendFooter = useRef(p.onFooter);
  sendFooter.current = p.onFooter;
  useEffect(() => sendFooter.current(footer), [footer]);

  const drawn = useMemo((): AtlasDrawn => ({ ...nothingDrawn, rows: m.rows.map((r) => r.id), cols: m.cols.map((c) => c.id) }), [m]);
  useDrawn(p, drawn);
  const sel = p.selection;
  const now = sel?.kind === "cell" ? sel : null;
  const rowAt = now === null || now.row === null ? -1 : m.rows.findIndex((r) => r.id === now.row);
  const colAt = now === null || now.col === null ? -1 : m.cols.findIndex((c) => c.id === now.col);
  const selected = now === null ? null : rowAt >= 0 && colAt >= 0 ? { row: rowAt, col: colAt } : rowAt >= 0 ? { row: rowAt } : { col: colAt };

  const root = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (rowAt < 0 || colAt < 0) return;
    root.current?.querySelector<HTMLElement>(`[data-cell="${rowAt},${colAt}"]`)?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
  }, [rowAt, colAt, m.mode]);

  const toolbar = useMemo((): ReactNode => {
    const total = m.kinds.reduce((n, k) => n + k.count, 0);
    const held = m.kinds.reduce((n, k) => (k.checked ? n : n + k.count), 0);
    return (
      <>
        <SegmentedControl<Mode>
          label={t("atlasTables.matrix.modes")}
          items={[
            { id: "projects", label: t("atlasTables.matrix.mode.projects") },
            { id: "packages", label: t("atlasTables.matrix.mode.packages") },
          ]}
          value={m.mode}
          onChange={(mode) => mode !== m.mode && onUrl(changedView(url, "path", { path: mode === "packages" ? ["packages"] : [], only: null, hide: [] }), true)}
        />
        {m.chips.map((c) => (
          <Chip key={c.id} icon={chipLook[c.id].icon} tone={chipLook[c.id].tone} pressed={c.on} title={t(`atlasTables.matrix.chipTip.${c.id}`)} onClick={() => onUrl(changedView(url, "narrow", { only: c.on ? null : c.id }))}>
            {t(`atlasTables.matrix.chip.${c.id}`, { count: grouped(c.count) })}
          </Chip>
        ))}
        <span className="ah-graph__footer" data-atlas-cap="" title={held > 0 ? t("atlasTables.matrix.showingTip.hidden", { count: grouped(held) }) : t("atlasTables.matrix.showingTip")}>
          {t(plural("atlasTables.matrix.showing", total), { shown: grouped(m.cells.length), total: grouped(total) })}
        </span>
      </>
    );
  }, [m, url, onUrl]);
  useToolbar(p.onToolbar, toolbar);

  const details = useMemo((): ReactNode | null => {
    if (selected === null) return null;
    const r = selected.row === undefined ? null : (m.rows[selected.row] ?? null);
    const c = selected.col === undefined ? null : (m.cols[selected.col] ?? null);
    if (r === null || c === null)
      return (
        <div data-matrix-selection="">
          <h4 className="ah-rule-title">{r ? t("atlasTables.matrix.row", { name: r.label }) : t("atlasTables.matrix.col", { name: c?.label ?? "" })}</h4>
        </div>
      );
    const kind = kindOf.get(`${r.id}|${c.id}`) ?? null;
    const loop = cellOf.get(`${r.id}|${c.id}`)?.loop;
    const word = kind === null ? t("atlasTables.matrix.kind.none") : kind === "tests" ? t("atlasTables.matrix.kind.tests") : kind === "transitive" ? t("atlasTables.matrix.kind.transitive") : t("atlasTables.matrix.kind.direct");
    return (
      <div data-matrix-selection="">
        <h4 className="ah-rule-title">{t(kind === null ? "atlasTables.matrix.pair.none" : "atlasTables.matrix.pair.reference", { row: r.label, col: c.label })}</h4>
        <p className="ah-row">
          <Chip icon={kind === null ? "unrelated" : "link"}>{word}</Chip>
          {kind === "cycle" && (
            <Chip tone="error" icon="update">
              {t("atlasTables.matrix.onCycle")}
            </Chip>
          )}
          {kind === "conflict" && (
            <Chip tone="warning" icon="warning">
              {t("atlasTables.matrix.conflict")}
            </Chip>
          )}
        </p>
        <p>
          <span className="ah-secondary">{t("atlasTables.matrix.from")}</span> <code className="ah-mono">{r.label}</code>
        </p>
        <p>
          <span className="ah-secondary">{t("atlasTables.matrix.to")}</span> <code className="ah-mono">{c.label}</code>
        </p>
        {c.note !== undefined && (
          <p>
            <span className="ah-secondary">{t("atlasTables.matrix.version")}</span> <code className="ah-mono">{c.note}</code>
          </p>
        )}
        {loop !== undefined && (
          <>
            <h4 className="ah-rule-title">{t("atlasTables.matrix.cycle.title")}</h4>
            <p>
              <code className="ah-mono" data-matrix-cycle="">
                {loop.map((id) => m.rows.find((x) => x.id === id)?.label ?? id).join(t("atlasTables.matrix.cycle.join"))}
              </code>
            </p>
            <p className="ah-secondary">{t("atlasTables.matrix.cycle.text", { count: loop.length - 1 })}</p>
          </>
        )}
        {kind === null && <p className="ah-secondary">{t("atlasTables.matrix.cell.none", { row: r.label, col: c.label })}</p>}
      </div>
    );
  }, [selected?.row, selected?.col, m, kindOf, cellOf]);
  useSlot(p.onInspector, details);

  const rows = useMemo((): MatrixHeader[] => m.rows.map((r) => ({ label: r.label, title: r.error ? t("atlasTables.matrix.head.cycle", { name: r.label }) : r.label, ...(r.error ? { tone: "error" as const } : {}) })), [m]);
  const cols = useMemo(
    (): MatrixHeader[] =>
      m.cols.map((c) => ({
        label: cut(c.label),
        title: c.warning
          ? t("atlasTables.matrix.head.conflict", { name: c.label, versions: c.note ?? "" })
          : c.error
            ? t("atlasTables.matrix.head.cycle", { name: c.label })
            : c.note !== undefined
              ? t("atlasTables.matrix.head.version", { name: c.label, versions: c.note })
              : c.label,
        ...(c.label.length > headCut ? { name: c.note !== undefined ? t("atlasTables.matrix.head.version", { name: c.label, versions: c.note }) : c.label } : {}),
        ...(c.note !== undefined ? { note: c.note } : {}),
        ...(c.error ? { tone: "error" as const } : c.warning ? { tone: "warning" as const } : {}),
      })),
    [m],
  );
  const cell = (_r: unknown, _c: unknown, i: number, j: number): MatrixCellSpec => {
    const r = m.rows[i];
    const c = m.cols[j];
    if (!r || !c) return { empty: true };
    if (m.mode === "projects" && r.id === c.id) return { value: "", dimmed: true, inert: true, label: t("atlasTables.matrix.cell.self", { row: r.label }) };
    const kind = kindOf.get(`${r.id}|${c.id}`);
    if (kind === undefined) return { empty: true, label: t("atlasTables.matrix.cell.none", { row: r.label, col: c.label }) };
    const label = t(`atlasTables.matrix.cell.${kind}`, { row: r.label, col: c.label });
    const look = m.mode === "packages" && kind === "transitive" ? { icon: "unrelated" as const } : cellLook[kind];
    return { icon: look.icon, ...("tone" in look && look.tone ? { tone: look.tone } : {}), ...(kind === "transitive" ? { empty: true } : {}), label, title: label };
  };

  if (m.footer.projects === 0)
    return (
      <EmptyState icon="project" title={t("atlasTables.matrix.empty.title")}>
        {t("atlasTables.matrix.empty.body")}
      </EmptyState>
    );
  return (
    <div className="ah-atlas__sheet" ref={root} data-atlas-matrix={m.mode}>
      <div data-matrix-legend="">
        <Legend row items={legendOf(m.mode)} />
      </div>
      <Matrix
        label={t(`atlasTables.matrix.label.${m.mode}`)}
        rows={rows}
        cols={cols}
        cell={cell}
        selected={selected}
        sticky
        colHeaders="vertical"
        corner={t(`atlasTables.matrix.corner.${m.mode}`)}
        onCellClick={(i, j) => onUrl(picked(url, now, m.rows[i]?.id ?? null, m.cols[j]?.id ?? null))}
        onRowClick={(i) => onUrl(picked(url, now, m.rows[i]?.id ?? null, null))}
        onColClick={(j) => onUrl(picked(url, now, null, m.cols[j]?.id ?? null))}
      />
      {(m.capped.rows > 0 || m.capped.cols > 0) && (
        <p className="ah-secondary" data-matrix-capped="">
          {t("atlasTables.matrix.capped", { rows: m.capped.rows, cols: m.capped.cols })}
        </p>
      )}
    </div>
  );
}

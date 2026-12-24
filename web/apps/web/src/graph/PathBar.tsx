import { useRef, useState, type KeyboardEvent } from "react";
import { Button, Dialog, DialogTrigger, Popover } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import type { WalkEdge, WalkNode } from "@agentshub/core/graph/view";
import { edgeTypeKey, edgeTypeOf } from "@agentshub/core/graph/vocab";
import { Chip } from "../ui/Chip";
import { ToolWindow } from "../ui/ToolWindow";
import { Icon } from "../ui/ui";
import { GraphSearch } from "./GraphSearch";

export const pathChoices = [0, 1, 2] as const;

const nameOf = (n: WalkNode) => n.task?.title || n.label || n.ref;

export interface PathBarProps {
  fromName: string;
  toName: string | null;
  scope: { project: string | null; org: string | null };
  found: number;
  chosen: 0 | 1 | 2;
  onTo: (ref: string) => void;
  onChoose: (path: 0 | 1 | 2) => void;
}

/** One radio group: the arrows move among the choices found; the keys 1-3 are the explorer's. */
function PathChoice(p: Pick<PathBarProps, "found" | "chosen" | "onChoose">) {
  const ref = useRef<HTMLDivElement>(null);
  const move = (by: number) => {
    for (let step = 1; step <= pathChoices.length; step++) {
      const at = (p.chosen + by * step + pathChoices.length * step) % pathChoices.length;
      if (at < p.found) {
        p.onChoose(pathChoices[at] as 0 | 1 | 2);
        ref.current?.querySelector<HTMLElement>(`[data-seg="${at + 1}"]`)?.focus();
        return;
      }
    }
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    if (e.key === "ArrowRight" || e.key === "ArrowDown") {
      e.preventDefault();
      move(1);
    } else if (e.key === "ArrowLeft" || e.key === "ArrowUp") {
      e.preventDefault();
      move(-1);
    }
  };
  return (
    <div className="ah-seg" role="radiogroup" aria-label={t("graphPath.choice")} onKeyDown={onKeyDown} ref={ref}>
      {pathChoices.map((i) => {
        const on = i === p.chosen && i < p.found;
        return (
          <button
            key={i}
            type="button"
            role="radio"
            className="ah-seg__item"
            data-seg={String(i + 1)}
            aria-checked={on}
            aria-keyshortcuts={String(i + 1)}
            disabled={i >= p.found}
            title={t("uiList.seg.withKey", { label: t("graphPath.choiceTip", { n: i + 1 }), key: String(i + 1) })}
            tabIndex={on ? 0 : -1}
            onClick={() => p.onChoose(i)}
          >
            <span>{i + 1}</span>
          </button>
        );
      })}
    </div>
  );
}

/** Keys typed in the "to" popover stay in it. */
export function PathBar(p: PathBarProps) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <Chip icon="locate" title={t("graphPath.from", { name: p.fromName })}>
        {p.fromName}
      </Chip>
      <Icon name="arrow-right" />
      <DialogTrigger isOpen={open} onOpenChange={setOpen}>
        <Button className="ah-chip ah-chip--btn" aria-haspopup="dialog" data-path-to="" {...(p.toName ? { "aria-description": t("graphPath.to", { name: p.toName }) } : {})}>
          <Icon name="flag" size={12} />
          <span>{p.toName ?? t("graphPath.toChoose")}</span>
        </Button>
        <Popover className="ah-overlay" placement="bottom start" offset={6}>
          <Dialog className="ah-popover ah-graph__to" aria-label={t("graphPath.toTitle")}>
            <div className="ah-popover__body">
              <GraphSearch
                scope={p.scope}
                onPick={(ref) => {
                  setOpen(false);
                  p.onTo(ref);
                }}
                onEscape={() => setOpen(false)}
              />
            </div>
          </Dialog>
        </Popover>
      </DialogTrigger>
      <PathChoice found={p.found} chosen={p.chosen} onChoose={p.onChoose} />
    </>
  );
}

export interface PathStepsProps {
  /** `edges[i]` joins `nodes[i]` and `nodes[i + 1]`. */
  path: { nodes: readonly WalkNode[]; edges: readonly WalkEdge[] };
  index: 0 | 1 | 2;
  selected: string | null;
  onSelect: (ref: string) => void;
  compact?: boolean;
}

export function PathSteps(p: PathStepsProps) {
  return (
    <div style={{ display: "grid", gridTemplateRows: "minmax(0, 1fr)", minHeight: 0, ...(p.compact ? { flex: "0 1 auto", maxHeight: "40%" } : { flex: "1 1 0" }) }}>
      <ToolWindow title={t("graphPath.stepsTitle", { n: p.index + 1 })}>
        <div className="ah-inspector">
          <div className="ah-inspector__section ah-secondary">{t("graphPath.steps", { count: p.path.edges.length })}</div>
          <ol className="ah-inspector__section ah-graph__steps ah-graph__links">
            {p.path.nodes.map((n, i) => {
              const edge = p.path.edges[i - 1];
              return (
                <li key={n.ref}>
                  <button type="button" data-path-step={n.ref} aria-current={p.selected === n.ref || undefined} className="ah-links__row" title={n.ref} onClick={() => p.onSelect(n.ref)}>
                    <span className="ah-links__title">{nameOf(n)}</span>
                    <span className="ah-links__end ah-secondary">{edge ? t("graphPath.via", { edge: t(edgeTypeKey(edgeTypeOf(edge.kind)) as "graph.edge.links") }) : ""}</span>
                  </button>
                </li>
              );
            })}
          </ol>
        </div>
      </ToolWindow>
    </div>
  );
}

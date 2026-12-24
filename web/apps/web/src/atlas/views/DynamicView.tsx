import { useEffect, useMemo, useRef, type ReactNode } from "react";
import { atlasFooter } from "@agentshub/core/atlas/footer";
import { deriveScenario, scenarioStep } from "@agentshub/core/atlas/scenario";
import { changedView, nothingDrawn, put, type AtlasDrawn } from "@agentshub/core/atlas/selection";
import { cardCounts } from "@agentshub/core/atlas/units";
import { t } from "@agentshub/core/i18n/t";
import { SequenceDiagram, type SequenceMessage, type SequenceSection } from "../../ui/atlas/SequenceDiagram";
import { EmptyState } from "../../ui/EmptyState";
import { Icon } from "../../ui/ui";
import { plural } from "../atlasText";
import type { AtlasCanvasProps } from "../types";
import { useToolbar } from "./canvasStage";
import { useDrawn, useOnUrl, useSlot } from "./viewHooks";

const byKey = (a: { key: string }, b: { key: string }) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0);
const notDerived = (state: string | undefined) => state !== undefined && state !== "derived";

export function DynamicView(p: AtlasCanvasProps) {
  const { url, set } = p;
  const onUrl = useOnUrl(p);
  const scenarios = useMemo(() => set.nodes.filter((n) => n.kind === "scenario").sort(byKey), [set]);
  const name = url.path[0];
  const current = name === undefined ? scenarios[0] : scenarios.find((n) => n.key === name || n.attrs.name === name);
  const key = current?.key ?? null;

  // How many steps are open is in the URL (`steps=`), so a reload or a shared link shows the same steps.
  const all = useMemo(() => deriveScenario(set, { ...url, steps: null }, Number.MAX_SAFE_INTEGER), [set, name]);
  // A number past the end selects and opens nothing. A step's number is its 1-based place in the scenario.
  const drawn = useMemo((): AtlasDrawn => ({ ...nothingDrawn, steps: all.messages.flatMap((m) => ("section" in m ? [] : [m.n])) }), [all]);
  useDrawn(p, drawn);
  const picked = p.selection;
  const step = picked?.kind === "step" ? picked.n : null;
  const limit = url.steps ?? scenarioStep;
  const view = useMemo(() => deriveScenario(set, url, limit, step), [set, name, step, limit]);
  useEffect(() => {
    if (key !== null && view.shown > limit) onUrl(put(url, { steps: view.shown }));
  }, [key, view.shown, limit]);

  const footer = useMemo(
    () => atlasFooter("dynamic", null, { participants: view.actors.length, shown: view.shown, steps: view.total, sectionsShown: view.sections.shown, sections: view.sections.total }, null, set.server, cardCounts("dynamic", set)),
    [view, set],
  );
  const sendFooter = useRef(p.onFooter);
  sendFooter.current = p.onFooter;
  useEffect(() => sendFooter.current(footer), [footer]);

  const { messages, sectionOf } = useMemo(() => {
    const sectionOf = new Map<number, string>();
    let at: string | null = null;
    for (const m of all.messages) {
      if ("section" in m) at = m.section;
      else if (at !== null) sectionOf.set(m.n, at);
    }
    const messages: (SequenceMessage | SequenceSection)[] = all.messages.map((m) => {
      if ("section" in m) return { section: m.section, note: t(plural("atlasTables.dynamic.sectionSteps", m.steps), { count: m.steps }) };
      const source = m.file === null ? t("atlasTables.dynamic.noSource") : m.line === null ? m.file : t("atlasTables.dynamic.sourceLine", { path: m.file, line: m.line });
      const off = notDerived(m.state);
      return {
        id: String(m.n),
        from: m.from,
        to: m.to,
        label: m.label,
        mono: m.mono,
        ...(off ? { state: "not-derived" as const } : {}),
        tooltip: off ? `${source} - ${t("atlasTables.dynamic.notDerived", { state: m.state ?? "" })}` : source,
      };
    });
    return { messages, sectionOf };
  }, [all]);

  const root = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (step === null) return;
    root.current?.querySelector<HTMLElement>(`[data-step="${step}"]`)?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
  }, [step, key]);

  const toolbar = useMemo(
    (): ReactNode => (
      <>
        <label className="ah-select" data-scenario-picker="">
          <select
            name="scenario"
            className="ah-input__el ah-select__el"
            aria-label={t("atlasTables.dynamic.picker")}
            value={key ?? ""}
            // Another scenario has other steps: the selected step does not carry over.
            onChange={(e) => onUrl(changedView(url, "path", { path: [e.currentTarget.value] }), true)}
          >
            {key === null && <option value="" disabled hidden />}
            {scenarios.map((s) => (
              <option key={s.key} value={s.key}>
                {s.label || s.key}
              </option>
            ))}
          </select>
          <Icon name="chevron-down" size={12} />
        </label>
        {key !== null && (
          <span className="ah-graph__footer" data-atlas-cap="" title={view.shown < view.total ? t("atlasTables.dynamic.showingTip.more", { shown: view.shown }) : t("atlasTables.dynamic.showingTip.all")}>
            {t(plural("atlasTables.dynamic.showing", view.total), { shown: view.shown, total: view.total })}
          </span>
        )}
      </>
    ),
    [scenarios, key, view.shown, view.total, url, onUrl],
  );
  useToolbar(p.onToolbar, toolbar);

  const details = useMemo((): ReactNode | null => {
    const found = step === null ? undefined : all.messages.find((m) => !("section" in m) && m.n === step);
    if (!found || "section" in found) return null;
    const at = found;
    const label = (id: string) => all.actors.find((a) => a.id === id)?.label ?? id;
    const off = notDerived(at.state);
    return (
      <div data-step-details="">
        <h4 className="ah-rule-title">{t("atlasTables.dynamic.stepTitle", { n: at.n, label: at.label })}</h4>
        <p>
          <span className="ah-secondary">{t("atlasTables.dynamic.source")}</span>{" "}
          <code className="ah-mono" data-step-source="">
            {at.file === null ? t("atlasTables.dynamic.noSource") : at.line === null ? at.file : t("atlasTables.dynamic.sourceLine", { path: at.file, line: at.line })}
          </code>
        </p>
        {/* The diagram prints the step's place in the scenario; the source's own number is shown here. */}
        <p>
          <span className="ah-secondary">{t("atlasTables.dynamic.number")}</span> <span data-step-number="">{t("atlasTables.dynamic.sourceNumber", { place: at.n, total: all.total, n: at.source })}</span>
        </p>
        {off && <p className="ah-secondary">{t("atlasTables.dynamic.notDerived", { state: at.state ?? "" })}</p>}
        {sectionOf.has(at.n) && (
          <p>
            <span className="ah-secondary">{t("atlasTables.dynamic.section")}</span> {sectionOf.get(at.n)}
          </p>
        )}
        {at.from === at.to ? (
          <p>{t("atlasTables.dynamic.inside", { actor: label(at.from) })}</p>
        ) : (
          <>
            <p>
              <span className="ah-secondary">{t("atlasTables.dynamic.from")}</span> {label(at.from)}
            </p>
            <p>
              <span className="ah-secondary">{t("atlasTables.dynamic.to")}</span> {label(at.to)}
            </p>
          </>
        )}
      </div>
    );
  }, [step, all, sectionOf]);
  useSlot(p.onInspector, details);

  if (key === null)
    return scenarios.length === 0 ? (
      <EmptyState icon="activity" title={t("atlasTables.dynamic.empty.title")}>
        {t("atlasTables.dynamic.empty.body")}
      </EmptyState>
    ) : (
      <EmptyState icon="activity" title={t("atlasTables.dynamic.unknown.title", { name: name ?? "" })}>
        {t("atlasTables.dynamic.unknown.body")}
      </EmptyState>
    );
  if (all.total === 0)
    return (
      <EmptyState icon="activity" title={t("atlasTables.dynamic.noSteps.title", { name: current?.label || key })}>
        {t("atlasTables.dynamic.noSteps.body")}
      </EmptyState>
    );
  return (
    <div className="ah-atlas__sheet" ref={root} data-atlas-scenario={key}>
      <SequenceDiagram
        label={t("atlasTables.dynamic.label")}
        actors={view.actors.map((a) => ({ id: a.id, label: a.label, state: a.planned ? ("planned" as const) : ("built" as const) }))}
        messages={messages}
        limit={view.shown}
        step={scenarioStep}
        onMore={() => onUrl(put(url, { steps: Math.min(view.total, view.shown + scenarioStep) }))}
        selectedId={step === null ? null : String(step)}
        onSelect={(id) => onUrl(put(url, { step: step === Number(id) ? null : Number(id) }))}
      />
    </div>
  );
}

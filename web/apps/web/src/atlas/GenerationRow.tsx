/** One row of the Atlas Activity (D182). */
import { formatRelative } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { Icon } from "../ui/ui";
import { grouped, plural, viewTitle, when } from "./atlasText";
import type { AtlasCheckVerdict, AtlasGenerationRow } from "./types";

export const byWord = (by: string) => (by === "refresh" ? t("atlasFrame.by.refresh") : t("atlasFrame.by.push"));

/** A check that did not run is never shown as unchanged. */
function verdictText(c: AtlasCheckVerdict): string {
  const view = viewTitle(c.view);
  switch (c.outcome) {
    case "changed":
      return t(plural("atlasFrame.check.changed", c.sourcesChanged), { view, count: grouped(c.sourcesChanged) });
    case "not-run":
      return t("atlasFrame.check.notRun", { view });
    case "unchanged":
      return t("atlasFrame.check.unchanged", { view });
  }
}

/** A title reaches neither keyboard nor touch, so each reason a check did not run is visible text. */
function CheckLine({ checks }: { checks: readonly AtlasCheckVerdict[] | undefined }) {
  if (checks === undefined || checks.length === 0) return null;
  const text = t("atlasFrame.checks", { verdicts: checks.map(verdictText).join(" · ") });
  const why = checks.flatMap((c) => (c.outcome === "not-run" && c.reason !== null ? [t("atlasFrame.check.notRunWhy", { view: viewTitle(c.view), reason: c.reason })] : []));
  return (
    <>
      <div className="ah-act__text ah-secondary" data-checks="">
        {text}
      </div>
      {why.map((w) => (
        <div key={w} className="ah-act__text ah-secondary" data-check-why="">
          {w}
        </div>
      ))}
    </>
  );
}

export function GenerationRow({ g }: { g: AtlasGenerationRow }) {
  const views = g.views ?? [];
  const subject = views.length === 0 ? null : t("atlasFrame.generationViews", { views: views.map(viewTitle).join(", ") });
  const at = new Date(g.at);
  const counts = g.counted
    ? [
        t(plural("atlasFrame.slots", g.slots), { count: grouped(g.slots) }),
        t("atlasFrame.edgesChanged", { added: grouped(g.added), removed: grouped(g.removed) }),
        t("atlasFrame.dropped", { count: grouped(g.dropped) }),
        t(plural("atlasFrame.attrs", g.attrsChanged), { count: grouped(g.attrsChanged) }),
      ].join(" · ")
    : t("atlasFrame.activityNotCounted");
  const run = [t(plural("atlasFrame.problems", g.problems), { count: grouped(g.problems) }), t(plural("atlasFrame.notes", g.notes), { count: grouped(g.notes) })].join(" · ");
  return (
    <li className="ah-act" data-generation={g.id}>
      <div className="ah-act__head">
        <span className="ah-secondary">
          <Icon name="cloud" />
        </span>
        <span className="ah-act__who">{byWord(g.by)}</span>
        <time className="ah-secondary ah-act__age" dateTime={g.at} title={when(g.at) ?? undefined}>
          {Number.isNaN(at.getTime()) ? when(g.at) : formatRelative(at, new Date())}
        </time>
      </div>
      <div className="ah-act__what" title={`${subject ?? t("atlasFrame.generationRow")} · ${counts} · ${run}`}>
        {subject === null ? (
          <span className="ah-act__subject">{t("atlasFrame.generationRow")}</span>
        ) : (
          <span className="ah-act__subject" data-views="">
            {subject}
          </span>
        )}
        <span className="ah-act__text ah-secondary">
          <span data-counts="">{counts}</span>
          {" · "}
          <span data-run="" className={g.problems > 0 ? "ah-atlas__gen-problems" : undefined}>
            {run}
          </span>
        </span>
      </div>
      <CheckLine checks={g.checks} />
    </li>
  );
}

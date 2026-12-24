// @vitest-environment jsdom
import { render, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { t } from "@agentshub/core/i18n/t";
import { GenerationRow } from "./GenerationRow";
import type { AtlasGenerationRow } from "./types";

const at = "2026-10-10T12:05:00Z";
const base: AtlasGenerationRow = { id: "g", at, by: "push", slots: 2, added: 0, removed: 0, dropped: 0, attrsChanged: 0, problems: 0, notes: 0, counted: true };

function row(g: AtlasGenerationRow): HTMLElement {
  const { container } = render(
    <ul>
      <GenerationRow g={g} />
    </ul>,
  );
  const li = container.querySelector<HTMLElement>("[data-generation]");
  if (li === null) throw new Error("no row drawn");
  return li;
}

describe("GenerationRow (the Atlas Activity row)", () => {
  it("names the generation's views and says its source checks, a not-run check as not run with its reason as visible text (keyboard and touch reach it)", () => {
    const g: AtlasGenerationRow = {
      ...base,
      views: ["landscape", "hooks"],
      checks: [
        { view: "landscape", outcome: "changed", sourcesChanged: 2, reason: null },
        { view: "hooks", outcome: "not-run", sourcesChanged: 0, reason: "no push of this organisation to check against" },
        { view: "deployment", outcome: "unchanged", sourcesChanged: 0, reason: null },
      ],
    };

    const li = row(g);

    expect(li.querySelector("[data-views]")?.textContent).toBe(t("atlasFrame.generationViews", { views: [t("atlas.view.landscape.title"), t("atlas.view.hooks.title")].join(", ") }));
    const verdicts = [
      t("atlasFrame.check.changed.other", { view: t("atlas.view.landscape.title"), count: "2" }),
      t("atlasFrame.check.notRun", { view: t("atlas.view.hooks.title") }),
      t("atlasFrame.check.unchanged", { view: t("atlas.view.deployment.title") }),
    ];
    const checks = li.querySelector("[data-checks]");
    expect(checks?.textContent).toBe(t("atlasFrame.checks", { verdicts: verdicts.join(" · ") }));
    expect(within(li).getByText(t("atlasFrame.check.notRunWhy", { view: t("atlas.view.hooks.title"), reason: "no push of this organisation to check against" }))).toBeTruthy();
  });

  it("an older generation (no views, no checks) says Generated alone: no view list and no check line, never a pass", () => {
    const li = row({ ...base, views: [] });

    expect(li.querySelector(".ah-act__subject")?.textContent).toBe(t("atlasFrame.generationRow"));
    expect(li.querySelector("[data-views]")).toBeNull();
    expect(li.querySelector("[data-checks]")).toBeNull();
  });
});

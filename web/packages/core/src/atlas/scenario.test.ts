import { describe, expect, it } from "vitest";
import { deriveScenario, type ScenarioView, orderedSteps } from "./scenario";
import { rawNode, row, setOf } from "./testing/build";
import { scenarioSet } from "./testing/sets";
import { defaultAtlasUrl } from "./url";

const url = (path: string[] = ["push"], step: number | null = null) => ({ ...defaultAtlasUrl("dynamic"), path, step });
const steps = (v: ScenarioView) => v.messages.filter((m): m is Extract<ScenarioView["messages"][number], { n: number }> => "n" in m);
const sections = (v: ScenarioView) => v.messages.filter((m) => "section" in m).map((m) => (m as { section: string }).section);

describe("deriveScenario", () => {
  it("steps numbered through sections", () => {
    const v = deriveScenario(scenarioSet(30, 10), url(), 20);
    expect(steps(v).map((m) => m.n)).toEqual(Array.from({ length: 20 }, (_, i) => i + 1));
    expect(sections(v)).toEqual(["s1", "s2"]);
    // a section heads its first step
    const i = v.messages.findIndex((m) => "section" in m && m.section === "s2");
    expect((v.messages[i + 1] as { n: number }).n).toBe(11);
    expect(v.actors).toEqual([
      { id: "cli", label: "CLI", planned: false },
      { id: "hub", label: "HUB", planned: false },
      { id: "store", label: "STORE", planned: false },
      { id: "db", label: "DB", planned: true },
    ]);
    expect(steps(v)[0]).toMatchObject({ from: "cli", to: "hub", label: "Tasks.Add0", mono: true, file: "src/Step0.cs", line: 10 });
    expect(steps(v)[1]?.mono).toBe(false);
  });

  it("20 of 64, then 40", () => {
    const set = scenarioSet(64, 10);
    const a = deriveScenario(set, url(), 20);
    expect([a.shown, a.total, a.sections.shown, a.sections.total]).toEqual([20, 64, 2, 7]);
    const b = deriveScenario(set, url(), 40);
    expect([b.shown, b.total, b.sections.shown, b.sections.total]).toEqual([40, 64, 4, 7]);
    expect(steps(b)).toHaveLength(40);
    expect(deriveScenario(set, url(), 80).shown).toBe(64);
  });

  it("the selected step (its place, the resolver's answer) opens the scenario far enough to show it", () => {
    const set = scenarioSet(64, 10);
    expect(deriveScenario(set, url(["push"]), 20, 30).shown).toBe(40);
    expect(deriveScenario(set, url(["push"]), 20, 40).shown).toBe(40);
    expect(deriveScenario(set, url(["push"]), 20, 41).shown).toBe(60);
    expect(deriveScenario(set, url(["push"]), 20, 5).shown).toBe(20);
    expect(deriveScenario(set, url(["push"]), 20, 999).shown).toBe(64);
  });

  it("not-derived steps kept with their state", () => {
    const v = deriveScenario(scenarioSet(64, 10), url(), 20);
    expect(steps(v)[2]).toMatchObject({ n: 3, state: "not-derived", file: null, line: null });
    expect(steps(v)[0]?.state).toBe("derived");
  });

  it("at most 6 actors, the rest one 'others' actor; actors from the steps when the scenario names none", () => {
    const eight = deriveScenario(scenarioSet(16, 10, ["a", "b", "c", "d", "e", "f", "g", "h"]), url(), 20);
    expect(eight.actors.map((a) => a.id)).toEqual(["a", "b", "c", "d", "e", "others"]);
    expect(steps(eight).every((m) => eight.actors.some((a) => a.id === m.from) && eight.actors.some((a) => a.id === m.to))).toBe(true);
    const refresh = deriveScenario(scenarioSet(), url(["refresh"]), 20);
    expect(refresh.actors.map((a) => a.id)).toEqual(["cli", "hub", "store"]);
    expect(deriveScenario(scenarioSet(), url(["nope"]), 20)).toEqual({ actors: [], messages: [], shown: 0, total: 0, sections: { shown: 0, total: 0 } });
  });

  /** One scenario "x" between a and b: its steps as [source number, section]. */
  const scenarioOf = (list: [number, string | null][]) =>
    setOf("dynamic", [
      rawNode("scenario:x", {
        attrs: [row("parser:scenarios", { name: "x", actors: [], steps: list.map(([n, section], i) => ({ n, from: "a", to: "b", label: `l${i}`, kind: "call", file: null, line: null, section, state: null })) }, "planned/scenarios.json")],
      }),
    ]);

  it("a step keeps the number its source gives it beside its place", () => {
    const steps = orderedSteps({ name: "x", actors: [], steps: [9, 5, 5, 2].map((n) => ({ n, from: "a", to: "b", label: `l${n}`, kind: null, file: null, line: null, section: null, state: null, node: null })) });
    expect(steps.map((s) => [s.n, s.source])).toEqual([
      [1, 2],
      [2, 5],
      [3, 5],
      [4, 9],
    ]);
  });

  it("a step's number is its place in the scenario: source numbers with gaps or repeats only order the steps", () => {
    const v = deriveScenario(
      scenarioOf([
        [5, null],
        [5, null],
        [9, null],
        [2, null],
      ]),
      url(["x"]),
      20,
    );
    expect(steps(v).map((m) => [m.n, m.label])).toEqual([
      [1, "l3"],
      [2, "l0"],
      [3, "l1"],
      [4, "l2"],
    ]);
    expect(new Set(steps(v).map((m) => m.n)).size).toBe(4);
  });

  it("a section name that comes again is another section: A, B, A are three, each with its own steps", () => {
    const set = scenarioOf([
      [1, "A"],
      [2, "A"],
      [3, "B"],
      [4, "A"],
    ]);
    const v = deriveScenario(set, url(["x"]), 20);
    expect(v.sections).toEqual({ shown: 3, total: 3 });
    expect(v.messages.filter((m) => "section" in m)).toEqual([
      { section: "A", note: "", steps: 2 },
      { section: "B", note: "", steps: 1 },
      { section: "A", note: "", steps: 1 },
    ]);
    // two steps shown: the first section only, of three
    expect(deriveScenario(set, url(["x"]), 2).sections).toEqual({ shown: 1, total: 3 });
  });
});

import { describe, expect, it } from "vitest";
import { bandZoneRounds, layoutBands } from "../bands";
import { selectLayout } from "../select";
import { layoutTables } from "../tables";
import { labelProblems } from "./audit";
import { bandPlate, intoOne, landscape } from "./bands";
import { generateTables } from "./tables";
import { median, report } from "./timing";

// Timing budgets (medians), run alone with `pnpm --dir web perf`; never loosen one in the change that misses it.
describe("band and table layout timing budgets (medians, run alone)", () => {
  it("layoutBands, landscape(1) (530 nodes / 720 edges), near: <= 25 ms", () => {
    const i = landscape(1);
    expect([i.nodes.length, i.groups.length]).toEqual([530, 13]);
    const ms = median(() => layoutBands(i));
    report("layoutBands landscape near", ms, 25);
    expect(ms).toBeLessThanOrEqual(25);
  });

  it("layoutBands, landscape(1), far: <= 10 ms", () => {
    const i = { ...landscape(1), zoom: "far" as const };
    const ms = median(() => layoutBands(i));
    report("layoutBands landscape far", ms, 10);
    expect(ms).toBeLessThanOrEqual(10);
  });

  it("selectLayout on landscape(1), near: <= 5 ms", () => {
    const l = layoutBands(landscape(1));
    const plate = bandPlate(l);
    const sel = l.nodes.find((n) => n.kind === "node")?.id ?? null;
    const ms = median(() => selectLayout(l, { selected: sel }, plate));
    report("selectLayout landscape near", ms, 5);
    expect(ms).toBeLessThanOrEqual(5);
  });

  it("layoutTables, 40 tables / 60 references: <= 10 ms", () => {
    const i = generateTables(1, { tables: 40, refs: 60 });
    expect([i.tables.filter((t) => t.outside !== true).length, i.refs.length]).toEqual([40, 60]);
    const ms = median(() => layoutTables(i));
    report("layoutTables 40/60", ms, 10);
    expect(ms).toBeLessThanOrEqual(10);
  });

  // the long gap-growth case: layout and checks timed apart
  it("36 plates on one run (a 10,200 px canvas): the layout <= 25 ms; its checks measured", () => {
    const i = intoOne(
      Array.from({ length: 36 }, (_, k) => `x${String(k).padStart(2, "0")}`),
      "implemented-by-a-very-long-kind-name",
    );
    const step = { nodeW: 208, cut: false };
    const { l } = bandZoneRounds(i, step);
    const plate = bandPlate(l);
    const layout = median(() => bandZoneRounds(i, step));
    const checks = median(() => labelProblems(l, selectLayout(l, { selected: null }, plate), plate));
    report("36 plates: bandZoneRounds", layout, 25);
    report("36 plates: selectLayout + labelProblems", checks, null);
    expect(layout).toBeLessThanOrEqual(25);
  });
});

// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { atlasFooter } from "@agentshub/core/atlas/footer";
import { deriveMatrix, matrixFooterExtra } from "@agentshub/core/atlas/matrix";
import { partsText } from "@agentshub/core/atlas/plural";
import { rawEdge, rawNode, row, setOf } from "@agentshub/core/atlas/testing/build";
import { matrixSet, scenarioSet } from "@agentshub/core/atlas/testing/sets";
import { cardCounts } from "@agentshub/core/atlas/units";
import { defaultAtlasUrl } from "@agentshub/core/atlas/url";
import { t } from "@agentshub/core/i18n/t";
import { DynamicView } from "./DynamicView";
import { MatrixView } from "./MatrixView";
import { mountView } from "./mountView";

const footerText = (parts: readonly { totals?: true }[] | null) => partsText((parts ?? []).filter((p) => !p.totals) as never);
const toolbar = (root: HTMLElement) => root.querySelector("[data-test-toolbar]") as HTMLElement;
const inspector = (root: HTMLElement) => root.querySelector("[data-test-inspector]") as HTMLElement;
const headers = (root: HTMLElement, role: "rowheader" | "columnheader") => [...root.querySelectorAll<HTMLElement>(`[role="${role}"]`)];
const names = (root: HTMLElement, role: "rowheader" | "columnheader") => headers(root, role).map((h) => h.querySelector(".ah-matrix__text")!.textContent);
const cell = (root: HTMLElement, row: string, col: string) => {
  const i = names(root, "rowheader").indexOf(row);
  const j = names(root, "columnheader").indexOf(col);
  expect([i, j], `${row} x ${col}`).not.toContain(-1);
  return root.querySelector<HTMLElement>(`[data-cell="${i},${j}"]`) as HTMLElement;
};
const chips = (root: HTMLElement) => [...toolbar(root).querySelectorAll<HTMLButtonElement>("button.ah-chip")];
const P = (name: string) => `solution-project:repo/${name}.csproj`;
const drawnIcons = (root: Element, within: string) => [...root.querySelectorAll(`${within} .ah-icon`)].filter((i) => i.innerHTML.trim() !== "");

// jsdom has no scrollIntoView; the views call it for a linked selection.
let scrolled: ReturnType<typeof vi.fn>;
beforeEach(() => {
  scrolled = vi.fn();
  (Element.prototype as unknown as { scrollIntoView: unknown }).scrollIntoView = scrolled;
});
afterEach(() => {
  delete (Element.prototype as unknown as Record<string, unknown>).scrollIntoView;
});

describe("MatrixView", () => {
  it("the matrix footer equals deriveMatrix's, in both modes", () => {
    for (const [path, mode] of [
      ["/atlas/matrix", "projects"],
      ["/atlas/matrix/packages", "packages"],
    ] as const) {
      const set = matrixSet();
      const v = mountView(MatrixView, path, set);
      const derived = deriveMatrix(set, { ...defaultAtlasUrl("matrix"), path: mode === "packages" ? ["packages"] : [] });
      const f = derived.footer;
      expect(v.seen.footer, mode).toEqual(atlasFooter("matrix", null, matrixFooterExtra(derived), null, set.server, cardCounts("matrix", set)));
      expect(v.container.querySelectorAll("[data-cell] .ah-icon").length, mode).toBe(f.dependencies);
      expect(drawnIcons(v.container, "[data-cell]").length, mode).toBe(f.dependencies);
      for (const part of ["[data-matrix-legend]", "[data-test-toolbar]"]) expect(drawnIcons(v.container, part).length, `${mode} ${part}`).toBe(v.container.querySelectorAll(`${part} .ah-icon`).length);
      v.unmount();
    }
    const v = mountView(MatrixView, "/atlas/matrix", matrixSet());
    expect(footerText(v.seen.footer)).toMatch(/^6 projects · \d+ dependencies · \d+ direct, \d+ transitive · 1 cycle, 3 projects$/);
    expect(toolbar(v.container).querySelector("[data-atlas-cap]")!.textContent).toMatch(/^showing (\d+) of \1 dependencies$/);
  });

  it("packages mode: the cap line counts every reference once, the left column agrees with the footer, and hide=direct hides a test project's own package", () => {
    const v = mountView(MatrixView, "/atlas/matrix/packages", matrixSet());
    expect(toolbar(v.container).querySelector("[data-atlas-cap]")!.textContent).toMatch(/^showing (\d+) of \1 dependencies$/);
    const direct = v.seen.filters!.groups!.find((g) => g.id === "kinds")!.rows.find((r) => r.type === "direct")!.count;
    expect(footerText(v.seen.footer)).toContain(`${direct} direct,`);
    expect(cell(v.container, "Tests", "xunit").querySelector(".ah-icon")).not.toBeNull();
    v.unmount();
    const h = mountView(MatrixView, "/atlas/matrix/packages?hide=direct", matrixSet());
    expect(cell(h.container, "Tests", "xunit").querySelector(".ah-icon")).toBeNull();
  });

  it("the footer says the cycles between projects and the version conflicts among packages; under only= it counts what is drawn", () => {
    const text = (path: string) => {
      const v = mountView(MatrixView, path, matrixSet());
      const said = footerText(v.seen.footer);
      v.unmount();
      return said;
    };
    expect(text("/atlas/matrix")).toMatch(/^6 projects · \d+ dependencies · \d+ direct, \d+ transitive · 1 cycle, 3 projects$/);
    expect(text("/atlas/matrix/packages")).toMatch(/^6 projects x 3 packages · \d+ dependencies · \d+ direct, \d+ transitive · 1 version conflict$/);
    expect(text("/atlas/matrix?only=cycles")).toBe("3 projects · 3 dependencies · 3 direct, 0 transitive · 1 cycle, 3 projects");
    expect(text("/atlas/matrix/packages?only=conflicts")).toBe("1 project x 1 package · 1 dependency · 1 direct, 0 transitive · 1 version conflict");
    expect(text("/atlas/matrix?hide=direct")).toMatch(/ · 0 cycles$/);
  });

  it("a column header cut to its end keeps its whole name for a screen reader; the headers are one tab stop", () => {
    const long = "AgentsHub.Modules.Tasks.Infrastructure.Persistence";
    const set = setOf("matrix", [rawNode("solution-project:a", { label: long }), rawNode("solution-project:b", { label: "Lib" })], [rawEdge("1", "solution-project:a", "references", "solution-project:b")]);
    const v = mountView(MatrixView, "/atlas/matrix", set);
    const col = headers(v.container, "columnheader")[names(v.container, "rowheader").indexOf(long)]!;
    expect(col.querySelector(".ah-matrix__text")!.textContent).not.toBe(long);
    expect(col.getAttribute("aria-label")).toBe(long);
    expect(
      headers(v.container, "columnheader")
        .find((h) => h.querySelector(".ah-matrix__text")!.textContent === "Lib")!
        .getAttribute("aria-label"),
    ).toBeNull();
    const all = [...headers(v.container, "columnheader"), ...headers(v.container, "rowheader")];
    expect(all.filter((h) => h.tabIndex === 0)).toHaveLength(1);
  });

  it("the inspector of a cell on a cycle spells the cycle out and says how to break it", () => {
    const v = mountView(MatrixView, `/atlas/matrix?row=${P("A")}&col=${P("B")}`, matrixSet());
    const panel = inspector(v.container).querySelector("[data-matrix-selection]")!;
    expect(panel.querySelector("[data-matrix-cycle]")!.textContent).toBe("A > B > C > A");
    expect(panel.textContent).toContain(t("atlasTables.matrix.cycle.text", { count: 3 }));
    v.unmount();
    const plain = mountView(MatrixView, `/atlas/matrix?row=${P("App")}&col=${P("A")}`, matrixSet());
    expect(inspector(plain.container).querySelector("[data-matrix-cycle]")).toBeNull();
  });

  it("a row header is toned for a cycle between projects only", () => {
    const pk = mountView(MatrixView, "/atlas/matrix/packages", matrixSet());
    expect(headers(pk.container, "rowheader").filter((h) => h.classList.contains("ah-matrix__head--error"))).toEqual([]);
  });

  it("a cell click selects and the URL carries row and col; the same click again clears; a header selects its line", () => {
    const v = mountView(MatrixView, "/atlas/matrix", matrixSet());
    expect(inspector(v.container).textContent).toBe("");
    fireEvent.click(cell(v.container, "App", "A"));
    expect(v.calls.at(-1)).toEqual({ url: `/atlas/matrix?row=${P("App")}&col=${P("A")}`, push: false });
    expect(cell(v.container, "App", "A").getAttribute("aria-pressed")).toBe("true");
    expect(v.container.querySelectorAll(".ah-cell--selected")).toHaveLength(1);
    expect(inspector(v.container).querySelector("[data-matrix-selection]")!.textContent).toContain(t("atlasTables.matrix.pair.reference", { row: "App", col: "A" }));

    fireEvent.click(cell(v.container, "App", "A"));
    expect(v.last()).toBe("/atlas/matrix");
    expect(v.container.querySelectorAll(".ah-cell--selected")).toHaveLength(0);

    fireEvent.click(headers(v.container, "rowheader")[names(v.container, "rowheader").indexOf("B")]!);
    expect(v.last()).toBe(`/atlas/matrix?row=${P("B")}`);
    fireEvent.click(headers(v.container, "columnheader")[names(v.container, "columnheader").indexOf("C")]!);
    expect(v.last()).toBe(`/atlas/matrix?col=${P("C")}`);
  });

  it("a cell is selected by its node, not by its name: two projects named alike select apart, and the arrows cross the namesake's row", () => {
    const [a, b, lib] = ["solution-project:a/App.csproj", "solution-project:b/App.csproj", "solution-project:c/Lib.csproj"] as const;
    const set = setOf("matrix", [rawNode(a, { label: "App" }), rawNode(b, { label: "App" }), rawNode(lib, { label: "Lib" })], [rawEdge("1", a, "references", lib), rawEdge("2", b, "references", lib)]);
    const v = mountView(MatrixView, "/atlas/matrix", set);
    expect(names(v.container, "rowheader")).toEqual(["App", "App", "Lib"]);
    const pressed = () => [...v.container.querySelectorAll<HTMLElement>("[data-cell][aria-pressed='true']")].map((c) => c.dataset.cell);
    const at = (i: number, j: number) => v.container.querySelector<HTMLElement>(`[data-cell="${i},${j}"]`)!;
    fireEvent.click(at(1, 2));
    expect(v.last()).toBe(`/atlas/matrix?row=${b}&col=${lib}`);
    expect(pressed()).toEqual(["1,2"]);
    expect(inspector(v.container).querySelector("[data-matrix-selection]")!.textContent).toContain(t("atlasTables.matrix.pair.reference", { row: "App", col: "Lib" }));
    fireEvent.keyDown(at(1, 2), { key: "ArrowUp" });
    expect(v.last()).toBe(`/atlas/matrix?row=${a}&col=${lib}`);
    expect(pressed()).toEqual(["0,2"]);
    fireEvent.click(at(0, 2));
    expect(v.last()).toBe("/atlas/matrix");
    v.unmount();
    const stale = mountView(MatrixView, "/atlas/matrix?row=solution-project:gone&col=App", set);
    expect(stale.container.querySelectorAll(".ah-cell--selected")).toHaveLength(0);
    expect(inspector(stale.container).textContent).toBe("");
  });

  it("a linked cell (?row=&col=) is drawn selected and scrolled into view, once; an unknown name selects nothing", () => {
    const v = mountView(MatrixView, `/atlas/matrix?row=${P("B")}&col=${P("C")}`, matrixSet());
    const on = cell(v.container, "B", "C");
    expect(on.getAttribute("aria-pressed")).toBe("true");
    expect(scrolled).toHaveBeenCalledTimes(1);
    expect(scrolled.mock.contexts[0]).toBe(on);
    expect(inspector(v.container).querySelector("[data-matrix-selection]")!.textContent).toContain(t("atlasTables.matrix.onCycle"));
    v.unmount();
    scrolled.mockClear();
    const none = mountView(MatrixView, `/atlas/matrix?row=${P("Nobody")}&col=${P("C")}`, matrixSet());
    expect(none.container.querySelectorAll(".ah-cell--selected")).toHaveLength(0);
    expect(scrolled).not.toHaveBeenCalled();
  });

  it("the Cycles chip narrows; at 0 it is gone; Version conflicts belongs to the packages mode", () => {
    const v = mountView(MatrixView, `/atlas/matrix?row=${P("App")}&col=${P("A")}`, matrixSet());
    expect(chips(v.container).map((c) => [c.textContent, c.getAttribute("aria-pressed")])).toEqual([["Cycles 1", "false"]]);
    expect(chips(v.container)[0]!.classList.contains("ah-chip--error")).toBe(true);
    fireEvent.click(chips(v.container)[0]!);
    expect(v.last()).toBe("/atlas/matrix?only=cycles");
    expect(names(v.container, "rowheader").slice().sort()).toEqual(["A", "B", "C"]);
    expect(names(v.container, "columnheader").slice().sort()).toEqual(["A", "B", "C"]);
    expect(chips(v.container)[0]!.getAttribute("aria-pressed")).toBe("true");
    fireEvent.click(chips(v.container)[0]!);
    expect(v.last()).toBe("/atlas/matrix");
    v.unmount();

    const flat = setOf("matrix", [rawNode("solution-project:a", { label: "a" }), rawNode("solution-project:b", { label: "b" })], [rawEdge("1", "solution-project:a", "references", "solution-project:b")]);
    expect(chips(mountView(MatrixView, "/atlas/matrix", flat).container)).toEqual([]);

    const pk = mountView(MatrixView, "/atlas/matrix/packages", matrixSet());
    expect(chips(pk.container).map((c) => c.textContent)).toEqual(["Version conflicts 1"]);
    expect(chips(pk.container)[0]!.classList.contains("ah-chip--warning")).toBe(true);
    fireEvent.click(chips(pk.container)[0]!);
    expect(pk.last()).toBe("/atlas/matrix/packages?only=conflicts");
    expect(names(pk.container, "columnheader")).toEqual(["Grpc"]);
  });

  it("the mode control switches projects x projects and projects x packages (pushed; selection and narrowing dropped)", () => {
    const v = mountView(MatrixView, `/atlas/matrix?row=${P("App")}&col=${P("A")}&only=cycles`, matrixSet());
    const modes = [...toolbar(v.container).querySelectorAll<HTMLButtonElement>(".ah-seg__item")];
    expect(modes.map((b) => b.textContent)).toEqual([t("atlasTables.matrix.mode.projects"), t("atlasTables.matrix.mode.packages")]);
    fireEvent.click(modes[1]!);
    expect(v.calls.at(-1)).toEqual({ url: "/atlas/matrix/packages", push: true });
    expect(names(v.container, "columnheader")).toEqual(["Grpc", "Json", "xunit"]);
  });

  it("cells and headers say what they are: the diagonal inert, a cycle the error tone, tests, a conflict with both versions; the legend names every mark drawn", () => {
    const v = mountView(MatrixView, "/atlas/matrix", matrixSet());
    const self = cell(v.container, "A", "A");
    expect(self.tagName).toBe("SPAN");
    expect(self.getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.self", { row: "A" }));
    const cyc = cell(v.container, "A", "B");
    expect(cyc.classList.contains("ah-cell--error")).toBe(true);
    expect(cyc.getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.cycle", { row: "A", col: "B" }));
    expect(cell(v.container, "Tests", "App").getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.tests", { row: "Tests", col: "App" }));
    expect(cell(v.container, "App", "A").getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.direct", { row: "App", col: "A" }));
    expect(cell(v.container, "App", "B").getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.transitive", { row: "App", col: "B" }));
    expect(cell(v.container, "Lib", "A").getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.none", { row: "Lib", col: "A" }));
    expect(headers(v.container, "rowheader")[names(v.container, "rowheader").indexOf("A")]!.classList.contains("ah-matrix__head--error")).toBe(true);
    const legend = (root: HTMLElement) => root.querySelector("[data-matrix-legend]")!.textContent;
    for (const k of ["direct", "transitive", "tests", "cycle"] as const) expect(legend(v.container), k).toContain(t(`atlasTables.matrix.legend.${k}`));
    expect(legend(v.container)).not.toContain(t("atlasTables.matrix.legend.conflict"));
    v.unmount();

    const pk = mountView(MatrixView, "/atlas/matrix/packages", matrixSet());
    const grpc = headers(pk.container, "columnheader")[0]!;
    expect(grpc.classList.contains("ah-matrix__head--warning")).toBe(true);
    expect(grpc.querySelector(".ah-matrix__note")!.textContent).toBe("1.2.0 / 1.3.0");
    const conflict = cell(pk.container, "B", "Grpc");
    expect(conflict.classList.contains("ah-cell--warning")).toBe(true);
    expect(conflict.getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.conflict", { row: "B", col: "Grpc" }));
    expect(cell(pk.container, "A", "Grpc").classList.contains("ah-cell--warning")).toBe(false);
    for (const k of ["direct", "transitive", "conflict"] as const) expect(legend(pk.container), k).toContain(t(`atlasTables.matrix.legend.${k}`));
    expect(legend(pk.container)).not.toContain(t("atlasTables.matrix.legend.cycle"));
  });

  it("the arrow keys move the selection to the neighbour cell; no project draws the EmptyState", () => {
    const v = mountView(MatrixView, `/atlas/matrix?row=${P("App")}&col=${P("A")}`, matrixSet());
    const cols = names(v.container, "columnheader");
    const next = cols[cols.indexOf("A") + 1] === "App" ? cols[cols.indexOf("A") + 2]! : cols[cols.indexOf("A") + 1]!;
    fireEvent.keyDown(cell(v.container, "App", "A"), { key: "ArrowRight" });
    expect(v.last()).toBe(`/atlas/matrix?row=${P("App")}&col=${P(next)}`);
    v.unmount();
    const none = mountView(MatrixView, "/atlas/matrix", setOf("matrix", []));
    expect(none.container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasTables.matrix.empty.title"));
    expect(none.container.querySelector(".ah-matrix")).toBeNull();
  });
});

describe("MatrixView: the reference kinds", () => {
  const rowsOf = (v: ReturnType<typeof mountView>) => v.seen.filters!.groups!.find((g) => g.id === "kinds")!;

  it("the left column's filter is the derivation's rows on hide=; a hidden kind leaves the cells, the footer and the cap line", () => {
    const set = matrixSet();
    const all = deriveMatrix(set, defaultAtlasUrl("matrix"));
    const v = mountView(MatrixView, "/atlas/matrix", set);
    expect(rowsOf(v).key).toBe("hide");
    expect(rowsOf(v).rows).toEqual(all.kinds);
    v.unmount();

    const transitive = all.kinds.find((k) => k.type === "transitive")!.count;
    const h = mountView(MatrixView, "/atlas/matrix?hide=transitive", set);
    expect(rowsOf(h).rows.find((r) => r.type === "transitive")).toEqual({ type: "transitive", count: transitive, checked: false });
    expect(h.container.querySelectorAll("[data-cell] .ah-icon").length).toBe(all.footer.dependencies - transitive);
    expect(drawnIcons(h.container, "[data-cell]").length).toBe(all.footer.dependencies - transitive);
    expect(cell(h.container, "App", "B").getAttribute("aria-label")).toBe(t("atlasTables.matrix.cell.none", { row: "App", col: "B" }));
    expect(toolbar(h.container).querySelector("[data-atlas-cap]")!.textContent).toBe(`showing ${all.footer.dependencies - transitive} of ${all.footer.dependencies} dependencies`);
    expect(footerText(h.seen.footer)).toContain(`${all.footer.dependencies - transitive} dependencies`);
    expect(chips(h.container).map((c) => c.textContent)).toEqual(["Cycles 1"]);
    h.unmount();

    const d = mountView(MatrixView, "/atlas/matrix?hide=direct", set);
    expect(chips(d.container)).toEqual([]);
    expect(d.container.querySelectorAll(".ah-cell--error")).toHaveLength(0);
  });
});

describe("DynamicView", () => {
  const steps = (root: HTMLElement) => [...root.querySelectorAll<HTMLElement>("[data-step]")];

  it("dynamic footer '4 participants · 20 of 64 steps · 2 of 7 sections'; the cap line says the same steps", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push", scenarioSet());
    expect(footerText(v.seen.footer)).toBe("4 participants · 20 of 64 steps · 2 of 7 sections");
    expect(steps(v.container)).toHaveLength(20);
    expect(toolbar(v.container).querySelector("[data-atlas-cap]")!.textContent).toBe("showing 20 of 64 steps");
    expect(v.container.querySelectorAll(".ah-seq__actor")).toHaveLength(4);
    expect([...v.container.querySelectorAll(".ah-seq__section")].map((s) => s.textContent)).toEqual(["s110 steps", "s210 steps"]);
  });

  it("step=30 opens 40 steps with step 30 selected and scrolled into view", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push?step=30", scenarioSet());
    expect(steps(v.container)).toHaveLength(40);
    const on = steps(v.container).find((s) => s.dataset.step === "30")!;
    expect(on.getAttribute("aria-pressed")).toBe("true");
    expect(steps(v.container).filter((s) => s.getAttribute("aria-pressed") === "true")).toHaveLength(1);
    expect(scrolled).toHaveBeenCalledTimes(1);
    expect(scrolled.mock.contexts[0]).toBe(on);
    expect(footerText(v.seen.footer)).toBe("4 participants · 40 of 64 steps · 4 of 7 sections");
    expect(v.calls).toEqual([{ url: "/atlas/dynamic/push?steps=40&step=30", push: false }]);
    v.unmount();
    const reload = mountView(DynamicView, "/atlas/dynamic/push?steps=40", scenarioSet());
    expect(steps(reload.container)).toHaveLength(40);
    expect(reload.calls).toEqual([]);
  });

  it("'Show 20 more' adds twenty steps, down to the last four", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push", scenarioSet());
    const more = () => [...v.container.querySelectorAll<HTMLButtonElement>(".ah-seq__more button")][0];
    expect(more()!.textContent).toBe("Show 20 more");
    fireEvent.click(more()!);
    expect(v.calls.at(-1)).toEqual({ url: "/atlas/dynamic/push?steps=40", push: false });
    expect(steps(v.container)).toHaveLength(40);
    expect(footerText(v.seen.footer)).toBe("4 participants · 40 of 64 steps · 4 of 7 sections");
    fireEvent.click(more()!);
    expect(v.last()).toBe("/atlas/dynamic/push?steps=60");
    expect(more()!.textContent).toBe("Show 4 more");
    fireEvent.click(more()!);
    expect(v.last()).toBe("/atlas/dynamic/push?steps=64");
    expect(steps(v.container)).toHaveLength(64);
    expect(more()).toBeUndefined();
    expect(footerText(v.seen.footer)).toBe("4 participants · 64 of 64 steps · 7 of 7 sections");
  });

  it("a step click selects it into the URL; the inspector shows its file and line; a step with no source says so; the same click clears", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push", scenarioSet());
    fireEvent.click(steps(v.container)[4]!);
    expect(v.calls.at(-1)).toEqual({ url: "/atlas/dynamic/push?step=5", push: false });
    const panel = () => inspector(v.container).querySelector("[data-step-details]")!;
    expect(panel().querySelector("h4")!.textContent).toBe("5. Tasks.Add4");
    expect(panel().querySelector("[data-step-source]")!.textContent).toBe("src/Step4.cs:14");
    expect(panel().textContent).toContain("s1");
    expect(panel().textContent).toContain("CLI");
    expect(panel().textContent).toContain("HUB");

    fireEvent.click(steps(v.container)[2]!);
    expect(v.last()).toBe("/atlas/dynamic/push?step=3");
    expect(panel().querySelector("[data-step-source]")!.textContent).toBe(t("atlasTables.dynamic.noSource"));
    expect(steps(v.container)[2]!.classList.contains("ah-seq__msg--planned")).toBe(true);
    expect(steps(v.container)[3]!.classList.contains("ah-seq__msg--planned")).toBe(false);

    fireEvent.click(steps(v.container)[2]!);
    expect(v.last()).toBe("/atlas/dynamic/push");
    expect(inspector(v.container).textContent).toBe("");
  });

  it("the scenario picker lists the scenarios and opens one (pushed, the step dropped); the first is open with none named", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push?steps=40&step=5", scenarioSet());
    const picker = toolbar(v.container).querySelector<HTMLSelectElement>("select")!;
    expect([...picker.options].map((o) => [o.value, o.textContent])).toEqual([
      ["push", "push"],
      ["refresh", "refresh"],
    ]);
    expect(picker.value).toBe("push");
    fireEvent.change(picker, { target: { value: "refresh" } });
    expect(v.calls.at(-1)).toEqual({ url: "/atlas/dynamic/refresh", push: true });
    expect(steps(v.container)).toHaveLength(2);
    expect(v.container.querySelector(".ah-seq__more")).toBeNull();
    expect(footerText(v.seen.footer)).toBe("3 participants · 2 of 2 steps · 1 of 1 section");
    v.unmount();
    const first = mountView(DynamicView, "/atlas/dynamic", scenarioSet());
    expect(toolbar(first.container).querySelector<HTMLSelectElement>("select")!.value).toBe("push");
    expect(steps(first.container)).toHaveLength(20);
  });

  it("a planned actor is drawn planned; a scenario that is not in the set, and a set with none, say so", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push", scenarioSet());
    const actors = [...v.container.querySelectorAll<HTMLElement>(".ah-seq__actor .ah-node")];
    expect(actors.map((a) => a.classList.contains("ah-node--planned"))).toEqual([false, false, false, true]);
    v.unmount();
    const unknown = mountView(DynamicView, "/atlas/dynamic/nope", scenarioSet());
    expect(unknown.container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasTables.dynamic.unknown.title", { name: "nope" }));
    expect(toolbar(unknown.container).querySelector("select")).not.toBeNull();
    unknown.unmount();
    const none = mountView(DynamicView, "/atlas/dynamic", setOf("dynamic", []));
    expect(none.container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasTables.dynamic.empty.title"));
  });
});

describe("DynamicView: empty and unusual scenarios", () => {
  const steps = (root: HTMLElement) => [...root.querySelectorAll<HTMLElement>("[data-step]")];
  const step = (n: number, section: string | null = null, label = `l${n}`) => ({ n, from: "a", to: "b", label, kind: "call", file: "src/x.cs", line: n, section, state: null });
  const scenario = (key: string, attrs: Record<string, unknown>) => rawNode(`scenario:${key}`, { label: key, attrs: [row("parser:scenarios", attrs, "planned/scenarios.json")] });

  it("a scenario with no step, or one that cannot be read, says so instead of drawing an empty diagram; the picker stays", () => {
    const set = setOf("dynamic", [scenario("empty", { name: "empty", actors: [], steps: [] }), scenario("broken", { name: "broken", steps: "none" })]);
    for (const key of ["empty", "broken"]) {
      const v = mountView(DynamicView, `/atlas/dynamic/${key}`, set);
      expect(v.container.querySelector(".ah-emptystate")?.textContent, key).toContain(t("atlasTables.dynamic.noSteps.title", { name: key }));
      expect(v.container.querySelector(".ah-seq"), key).toBeNull();
      expect(toolbar(v.container).querySelector<HTMLSelectElement>("select")!.value, key).toBe(key);
      v.unmount();
    }
  });

  it("a step that is not derived from code is announced as that, never as planned", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push", scenarioSet());
    const off = steps(v.container)[2]!;
    expect(off.getAttribute("aria-label")).toContain(t("uiAtlasDiagrams.seq.notDerived"));
    expect(off.getAttribute("aria-label")).not.toContain(t("uiAtlasDiagrams.seq.planned"));
    expect(off.dataset.state).toBe("not-derived");
    expect(steps(v.container)[3]!.dataset.state).toBeUndefined();
  });

  it("source numbers with gaps or repeats: the diagram, the inspector and the URL say the same number, and data-step is unique", () => {
    const set = setOf("dynamic", [scenario("x", { name: "x", actors: [], steps: [step(5), step(5, null, "again"), step(9), step(2)] })]);
    const v = mountView(DynamicView, "/atlas/dynamic/x", set);
    expect(steps(v.container).map((s) => s.dataset.step)).toEqual(["1", "2", "3", "4"]);
    expect(steps(v.container).map((s) => s.querySelector(".ah-edge-label")!.textContent)).toEqual(["1. l2", "2. l5", "3. again", "4. l9"]);
    fireEvent.click(steps(v.container)[2]!);
    expect(v.last()).toBe("/atlas/dynamic/x?step=3");
    expect(inspector(v.container).querySelector("[data-step-details] h4")!.textContent).toBe("3. again");
    expect(inspector(v.container).querySelector("[data-step-number]")!.textContent).toBe(t("atlasTables.dynamic.sourceNumber", { place: 3, total: 4, n: 5 }));
    expect(
      steps(v.container)
        .filter((s) => s.getAttribute("aria-pressed") === "true")
        .map((s) => s.dataset.step),
    ).toEqual(["3"]);
  });

  it("?step=500 on 64 steps selects nothing and opens nothing further", () => {
    const v = mountView(DynamicView, "/atlas/dynamic/push?step=500", scenarioSet());
    expect(steps(v.container)).toHaveLength(20);
    expect(steps(v.container).filter((s) => s.getAttribute("aria-pressed") === "true")).toEqual([]);
    expect(inspector(v.container).textContent).toBe("");
    expect(v.calls).toEqual([]);
  });

  it("a section name that comes again is drawn and counted as another section, each with its own steps", () => {
    const set = setOf("dynamic", [scenario("x", { name: "x", actors: [], steps: [step(1, "A"), step(2, "A"), step(3, "B"), step(4, "A")] })]);
    const v = mountView(DynamicView, "/atlas/dynamic/x", set);
    expect([...v.container.querySelectorAll(".ah-seq__section")].map((s) => s.textContent)).toEqual(["A2 steps", "B1 step", "A1 step"]);
    expect(footerText(v.seen.footer)).toBe("2 participants · 4 of 4 steps · 3 of 3 sections");
  });

  it("one step is 'showing 1 of 1 step'; the actor that stands for the rest is named from the catalogue", () => {
    const one = mountView(DynamicView, "/atlas/dynamic/x", setOf("dynamic", [scenario("x", { name: "x", actors: [], steps: [step(1)] })]));
    expect(toolbar(one.container).querySelector("[data-atlas-cap]")!.textContent).toBe("showing 1 of 1 step");
    one.unmount();
    const many = mountView(DynamicView, "/atlas/dynamic/push", scenarioSet(16, 10, ["a", "b", "c", "d", "e", "f", "g", "h"]));
    expect([...many.container.querySelectorAll(".ah-seq__actor .ah-node__title")].at(-1)!.textContent).toBe(t("atlas.scenario.others"));
  });
});

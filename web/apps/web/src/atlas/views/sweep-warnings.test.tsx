// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { rawEdge, rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import { t } from "@agentshub/core/i18n/t";
import { comp, mountAtlas, nothing, of, resetPage, roundTrips, spread, warmUpEach } from "../../testing/atlasSweep";
import { mismatches } from "./nodeNotes";
import { containerOfModule } from "./ProjectView";
vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

warmUpEach(["project", "landscape"]);
afterEach(resetPage);

describe("warnings", () => {
  it("a Project stack says its group, not 'Other'", () => {
    const m = mountAtlas("/atlas/project/many/container?zoom=far");
    const stack = m.stack() as HTMLElement;
    expect(stack.dataset.count).toBe("9");
    expect(stack.textContent).toContain("+9 more");
    expect(stack.textContent).toContain("many");
    expect(stack.textContent).not.toContain("Other");
    m.done();
  });

  it("a module spread over two containers opens in the one that holds most of it (ties by key), and its line says how many are elsewhere", () => {
    expect(containerOfModule(spread(), "spread", "M.Shared")).toBe("hub");
    const tie = setOf("project", [rawNode("container:b", of("k")), rawNode("container:a", of("k")), comp("k", "M.T", "One", "b"), comp("k", "M.T", "Two", "a")]);
    expect(containerOfModule(tie, "k", "M.T")).toBe("a");
    const m = mountAtlas("/atlas/project/spread/component");
    const line = m.nodes().find((n) => n.dataset.node === "module:M.Shared") as HTMLElement;
    expect(line.getAttribute("aria-label")).toContain(t("atlasProject.module.elsewhere", { count: 1 }));
    fireEvent.keyDown(line, { key: "Enter" });
    expect(m.last()?.path).toEqual(["spread", "component", "hub", "M.Shared"]);
    m.done();
  });

  it("a module no container names cannot be opened, and says so", () => {
    const m = mountAtlas("/atlas/project/spread/component");
    const line = m.nodes().find((n) => n.dataset.node === "module:M.Orphan") as HTMLElement;
    expect(line.getAttribute("aria-label")).toContain(t("atlasProject.module.noContainer"));
    expect(line.title || line.getAttribute("data-tooltip") || line.getAttribute("aria-label")).toContain(t("atlasProject.module.noContainer"));
    fireEvent.keyDown(line, { key: "Enter" });
    expect(m.writes.filter((w) => w.push)).toEqual([]);
    m.done();
  });

  it("components of the global namespace are the module of their project's name - drawn with a name, and it opens", () => {
    const m = mountAtlas("/atlas/project/glob/component");
    // The views tree has `data-node` rows of its own.
    const drawn = () => [...(m.stage()?.querySelectorAll<HTMLElement>("[data-node]") ?? [])];
    expect(
      drawn()
        .map((n) => n.dataset.node)
        .sort(),
    ).toEqual(["module:Hub.Tasks", "module:hub"]);
    const line = drawn().find((n) => n.dataset.node === "module:hub") as HTMLElement;
    expect(line.textContent).toContain("hub");
    expect(line.dataset.count ?? line.textContent).toBeTruthy();
    fireEvent.keyDown(line, { key: "Enter" });
    expect(m.last()?.path).toEqual(["glob", "component", "hub", "hub"]);
    expect(drawn().map((n) => n.dataset.node)).toEqual(expect.arrayContaining(["component:.Program", "component:.Startup"]));
    roundTrips(m, "glob");
    m.done();
  });

  it("a plain mismatch is the hub account's only when both values are access rights; else it is the fact's own value", () => {
    expect(mismatches({ declared: "M", observed: "R" }, true)).toEqual([{ who: "hub", declared: "M", observed: "R" }]);
    expect(mismatches({ declared: "auto", observed: "manual" }, true)).toEqual([{ who: "fact", declared: "auto", observed: "manual" }]);
    expect(mismatches({ declared: "M", observed: "manual" }, true)).toEqual([{ who: "fact", declared: "M", observed: "manual" }]);
    expect(mismatches({ declared: "M", observed: "R" }, false)).toEqual([{ who: "fact", declared: "M", observed: "R" }]);
  });

  it("'The next ones' of a stack come in rank order - the most connected first -, not by name", () => {
    const m = mountAtlas("/atlas/landscape?zoom=far");
    const skills = m.nodes().find((n) => n.dataset.count === "7" && (n.dataset.node ?? "").includes("skill")) as HTMLElement;
    fireEvent.click(skills);
    const next = [...m.root.querySelectorAll<HTMLElement>("[data-stack-member]")].map((x) => x.dataset.stackMember);
    expect(next).toEqual(["skill:s6", "skill:s5", "skill:s4", "skill:s3", "skill:s2", "skill:s1", "skill:s0"]);
    m.done();
  });
});

describe("a node removed since is a real selection in 'What changed since'", () => {
  it("the removed node is pressed and marked removed, the inspector shows its details from the set then (marked removed), its connections the past's", () => {
    const then = setOf("landscape", [rawNode("skill:a"), rawNode("skill:gone"), rawNode("file:C:/x.md")], [rawEdge("e1", "skill:gone", "references", "file:C:/x.md")]);
    const now = setOf("landscape", [rawNode("skill:a"), rawNode("file:C:/x.md")], []);
    for (const width of [1920, 1280]) {
      const m = mountAtlas("/atlas/landscape?zoom=near&node=skill:gone&asof=2026-10-01T08:00:00Z&diff=1", { set: now, then, width });
      const gone = m.stage()?.querySelector<HTMLElement>('[data-node="skill:gone"]') ?? null;
      expect(gone?.getAttribute("aria-pressed")).toBe("true");
      expect(gone?.dataset.diff).toBe("removed");
      expect(m.right()?.textContent).not.toContain(nothing());
      expect(m.right()?.querySelector("[data-full-name]")?.textContent).toBe("gone");
      expect(m.right()?.querySelector("[data-removed]")?.textContent).toContain(t("atlasAsof.legend.removed"));
      expect([...(m.right()?.querySelectorAll("[data-connections] .ah-links__row") ?? [])].map((r) => r.getAttribute("title"))).toEqual(["file:C:/x.md"]);
      m.done();
    }
    const here = mountAtlas("/atlas/landscape?zoom=near&node=skill:a&asof=2026-10-01T08:00:00Z&diff=1", { set: now, then });
    expect(here.right()?.querySelector("[data-full-name]")?.textContent).toBe("a");
    expect(here.right()?.querySelector("[data-removed]")).toBeNull();
    here.done();
    const asItWas = mountAtlas("/atlas/landscape?zoom=near&node=skill:gone&asof=2026-10-01T08:00:00Z", { set: now, then });
    expect(asItWas.right()?.textContent).toContain(nothing());
    asItWas.done();
  });
});

// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { dataModelSet } from "@agentshub/core/atlas/testing/sets";
import type { AtlasUrl } from "@agentshub/core/atlas/url";
import type { AtlasViewId } from "@agentshub/core/atlas/views";
import { t } from "@agentshub/core/i18n/t";
import { eachAlone, home, live, mountAtlas, named, resetPage, roundTrips, rowsOf, says, warmUpEach } from "../../testing/atlasSweep";
vi.mock("../../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

warmUpEach(["landscape", "data-model", "matrix", "dynamic", "project"]);
afterEach(resetPage);

describe("a control of the frame selects only what the resolver answered for (every view of the registry)", () => {
  it("a connection row to a node a filter hides is no live button - it says why, a click writes nothing, the selection stays", () => {
    const m = mountAtlas("/atlas/landscape?zoom=near&node=skill:s3&hide=claude-md");
    expect(says(m)).toBe("node:skill:s3");
    const row = rowsOf(m).find((r) => r.getAttribute("title") === "claude-md:C:/f0.md") as HTMLElement;
    expect(row.getAttribute("aria-disabled")).toBe("true");
    expect(row.textContent).toContain(t("atlasFrame.row.hidden"));
    expect(row.getAttribute("aria-label")).toBe(t("atlasFrame.rowOff", { name: "C:/f0.md", reason: t("atlasFrame.row.hidden") }));
    fireEvent.click(row);
    expect(m.writes).toEqual([]);
    expect(says(m)).toBe("node:skill:s3");
    expect(m.stage()?.querySelector("[aria-pressed='true'][data-node]")?.getAttribute("data-node")).toBe("skill:s3");
    m.done();
    const shown = mountAtlas("/atlas/landscape?zoom=near&node=skill:s3");
    const on = rowsOf(shown).find((r) => r.getAttribute("title") === "claude-md:C:/f0.md") as HTMLElement;
    expect(on.getAttribute("aria-disabled")).toBeNull();
    fireEvent.click(on);
    expect(shown.last()?.node).toBe("claude-md:C:/f0.md");
    expect(says(shown)).toBe("node:claude-md:C:/f0.md");
    shown.done();
  });

  it("a row to a node the level stacks (Far) is live: selected, the layout draws it", () => {
    const m = mountAtlas("/atlas/landscape?zoom=far&node=skill:s9");
    const rows = rowsOf(m);
    expect(rows.length).toBe(9);
    for (const r of rows) expect(r.getAttribute("aria-disabled"), r.title).toBeNull();
    fireEvent.click(rows[8] as HTMLElement);
    expect(says(m)).toBe(named(m.last() as AtlasUrl));
    expect(says(m)).not.toBe("");
    m.done();
  });

  it("the data model: a row to a table of another module opens that module with the table selected", () => {
    const set = dataModelSet();
    const moduleOf = (ref: string) => (set.nodes.find((n) => n.ref === ref)?.attrs.module as string | undefined) ?? "";
    const tables = set.nodes.filter((n) => n.kind === "table");
    let tried = 0;
    for (const table of tables) {
      const m = mountAtlas(`/atlas/data-model/${encodeURIComponent(moduleOf(table.ref))}?table=${encodeURIComponent(table.ref)}`);
      for (let i = 0; i < rowsOf(m).length; i++) {
        const one = mountAtlas(`/atlas/data-model/${encodeURIComponent(moduleOf(table.ref))}?table=${encodeURIComponent(table.ref)}`);
        const row = rowsOf(one)[i] as HTMLElement;
        const ref = row.title;
        if (live(row)) {
          fireEvent.click(row);
          tried++;
          expect(one.last()?.node, ref).toBe(ref);
          expect(says(one), ref).toBe(`node:${ref}`);
          roundTrips(one, ref);
        } else expect(row.textContent, ref).toMatch(new RegExp(`${t("atlasFrame.row.hidden")}|${t("atlasFrame.row.level")}`));
        one.done();
      }
      m.done();
    }
    expect(tried).toBeGreaterThan(0);
  }, 60_000);

  it("the home: every card, selected and opened - what is selected is what the address names", () => {
    expect(eachAlone("/atlas", ".ah-atlas__grid button")).toBe(home.cards.length);
    expect(eachAlone("/atlas?node=landscape", ".ah-atlas__grid button")).toBe(home.cards.length);
    const m = mountAtlas("/atlas");
    fireEvent.click(m.root.querySelector(".ah-atlas__grid button") as HTMLElement);
    expect(says(m)).toBe(`card:${home.cards[0]?.view}`);
    m.done();
  });

  it("a search hit opens what its view selects by: a project its matrix row, a scenario its sequence, a step-bearing hit its step; a hit the view cannot show opens it with nothing selected", () => {
    const open = (view: AtlasViewId, hit: { ref: string; kind: string; key: string }) => {
      const m = mountAtlas("/atlas?q=x", { search: [{ view, total: 1, hits: [{ ...hit, label: "", work: false }] }] });
      fireEvent.click(m.root.querySelector("[data-hit]") as HTMLElement);
      const out = { href: m.hrefs().at(-1), says: says(m), push: m.writes.at(-1)?.push };
      m.done();
      return out;
    };
    expect(open("matrix", { ref: "solution-project:repo/A.csproj", kind: "solution-project", key: "repo/A.csproj" })).toEqual({
      href: "/atlas/matrix?row=solution-project:repo/A.csproj",
      says: "cell:solution-project:repo/A.csproj|",
      push: true,
    });
    expect(open("matrix", { ref: "package:Some.Pkg", kind: "package", key: "Some.Pkg" })).toEqual({ href: "/atlas/matrix", says: "", push: true });
    expect(open("dynamic", { ref: "scenario:refresh", kind: "scenario", key: "refresh" })).toMatchObject({ href: "/atlas/dynamic/refresh", says: "" });
    expect(open("dynamic", { ref: "rpc:Tasks/Add", kind: "rpc", key: "Tasks/Add" })).toMatchObject({ href: "/atlas/dynamic", says: "" });
    expect(open("landscape", { ref: "skill:s3", kind: "skill", key: "s3" })).toMatchObject({ href: "/atlas/landscape?node=skill:s3", says: "node:skill:s3" });
    expect(open("data-model", { ref: "table:repo@ubt_Task", kind: "table", key: "repo@ubt_Task" })).toMatchObject({ href: "/atlas/data-model?table=table:repo@ubt_Task", says: "node:table:repo@ubt_Task" });
    // The data model draws tables only; the project view draws one project's level and a hit does not say whose it
    // is.
    expect(open("data-model", { ref: "file:repo/Migrations/Snapshot.cs", kind: "file", key: "repo/Migrations/Snapshot.cs" })).toMatchObject({ href: "/atlas/data-model", says: "" });
    expect(open("project", { ref: "container:hub", kind: "container", key: "hub" })).toMatchObject({ href: "/atlas/project", says: "" });
  });
});

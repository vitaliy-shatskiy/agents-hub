// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { bandId } from "@agentshub/core/atlas/canvas";
import { dataModelSet } from "@agentshub/core/atlas/testing/sets";
import { tableMetrics } from "@agentshub/core/layout/tables";
import { DataModelView } from "./DataModelView";
import { mountView } from "./mountView";

const entity = (root: HTMLElement, ref: string) => root.querySelector<HTMLElement>(`[data-entity="${bandId(ref)}"]`);

describe("DataModelView", () => {
  it("Columns shows every column of the module and outside tables as plain nodes", () => {
    const v = mountView(DataModelView, "/atlas/data-model/Tasks", dataModelSet());
    const root = v.container;
    const comment = entity(root, "table:repo@ubt_Comment") as HTMLElement;
    for (const c of ["Id", "TaskId", "ParentId", "FactId"]) expect(comment.textContent).toContain(c);
    expect(entity(root, "table:repo@ubt_Task")?.textContent).toContain("Title");
    const outside = entity(root, "table:repo@mem_Fact") as HTMLElement;
    expect(outside).not.toBeNull();
    expect(outside.textContent).not.toContain("Id");
    expect(entity(root, "table:repo@mem_Source")).toBeNull();
  });

  it("a reference ends on its FK row", () => {
    const v = mountView(DataModelView, "/atlas/data-model/Tasks", dataModelSet());
    const comment = entity(v.container, "table:repo@ubt_Comment") as HTMLElement;
    const top = Number.parseFloat(comment.style.top);
    const rows = [...comment.querySelectorAll(".ah-entity__row")].map((r) => r.textContent ?? "");
    const at = rows.findIndex((r) => r.includes("TaskId"));
    expect(at).toBeGreaterThanOrEqual(0);
    // the border, the 28 px header, 24 px rows: the line leaves the TaskId row at its centre
    const m = tableMetrics;
    const rowCentre = top + m.border + m.headH + m.rowH * at + Math.floor(m.rowH / 2);
    const path = v.container.querySelector('[data-edge="1:0"]')?.getAttribute("d") ?? "";
    const ys = [...path.matchAll(/[ML]([\d.]+) ([\d.]+)/g)].map((m) => Number(m[2]) - 0.5);
    expect(ys).toContain(rowCentre);
  });

  it("Enter on a table at Modules opens its module; Backspace goes back to Modules", () => {
    const v = mountView(DataModelView, "/atlas/data-model?table=table:repo@ubt_Task", dataModelSet());
    const node = v.container.querySelector(`[data-node="${bandId("table:repo@ubt_Task")}"]`) as HTMLElement;
    fireEvent.click(node);
    expect(v.last()).toBe("/atlas/data-model/Tasks?table=table:repo@ubt_Task");
    fireEvent.keyDown(v.stage(), { key: "Backspace" });
    expect(v.last()).toBe("/atlas/data-model?table=table:repo@ubt_Task");
  });
  it("the EmptyState of a module nothing belongs to draws its icon: a name of the design system's set", () => {
    const v = mountView(DataModelView, "/atlas/data-model/Nope", dataModelSet());
    const icon = v.container.querySelector(".ah-emptystate .ah-icon");
    expect(icon).not.toBeNull();
    expect(icon!.innerHTML.trim()).not.toBe("");
  });
});

// @vitest-environment jsdom
import { fireEvent } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { bandId } from "@agentshub/core/atlas/canvas";
import { partsText } from "@agentshub/core/atlas/plural";
import { deploymentSet } from "@agentshub/core/atlas/testing/sets";
import { DeploymentView } from "./DeploymentView";
import { mountView } from "./mountView";

const footerText = (parts: readonly { totals?: true }[] | null) => partsText((parts ?? []).filter((p) => !p.totals) as never);
const data = "directory:C:/ProgramData/AgentsHub";
const logs = "directory:C:/ProgramData/AgentsHub/logs";

describe("DeploymentView", () => {
  it("chips narrow and keep their counts; the footer counts what is drawn", () => {
    const v = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
    const chips = () => [...v.container.querySelectorAll<HTMLButtonElement>("[data-test-toolbar] button[aria-pressed]")];
    expect(chips().map((c) => c.textContent)).toEqual(["Mismatches 1", "Observed, not declared 1", "Declared, not observed 1"]);
    expect(footerText(v.seen.footer)).toBe("5 nodes in 4 groups · 4 edges · 1 mismatch · 1 observed, not declared · 1 declared, not observed");
    fireEvent.click(chips()[0] as HTMLButtonElement);
    expect(v.last()).toBe("/atlas/deployment?only=mismatch");
    expect(chips().map((c) => [c.textContent, c.getAttribute("aria-pressed")])).toEqual([
      ["Mismatches 1", "true"],
      ["Observed, not declared 1", "false"],
      ["Declared, not observed 1", "false"],
    ]);
    expect(footerText(v.seen.footer)).toBe("1 node in 1 group · 0 edges · 1 mismatch · 0 observed, not declared · 0 declared, not observed");
    expect(v.container.querySelectorAll("[data-node]").length).toBe(1);
    expect(v.seen.filters?.nodes?.filter((r) => r.checked).reduce((a, r) => a + r.count, 0)).toBe(1);
  });

  it("a selected resource draws its access lines", () => {
    const edges = (u: string) => [...mountView(DeploymentView, u, deploymentSet()).container.querySelectorAll("path[data-edge]")].map((p) => [p.getAttribute("data-edge"), p.classList.contains("ah-edge--selected")]);
    const before = edges("/atlas/deployment");
    expect(before.filter((e) => String(e[0]).includes(data))).toEqual([]);
    const after = edges(`/atlas/deployment?node=${encodeURIComponent(data)}`);
    expect(after.filter((e) => String(e[0]).includes(`service:AgentsHub|${data}`))).toEqual([[`service:AgentsHub|${data}|quiet`, true]]);
    expect(after.filter((e) => String(e[0]).includes(logs))).toEqual([]);
  });

  it("the access badges and the mismatch chip of the principal, both rights in its tooltip in words", () => {
    const v = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
    const node = (ref: string) => v.container.querySelector(`[data-node="${bandId(ref)}"]`) as HTMLElement;
    expect(node(data).textContent).toContain("hub M");
    expect(node(data).textContent).toContain("owner F");
    const mismatch = node(logs).querySelector(".ah-chip--error") as HTMLElement;
    expect(mismatch.getAttribute("title")).toBe("mismatch: the hub account declared M, observed R");
    expect(mismatch.textContent).toContain("hub R");
  });

  it("the inspector's Declared and observed section: both values per fact", () => {
    const v = mountView(DeploymentView, `/atlas/deployment?node=${encodeURIComponent(logs)}`, deploymentSet());
    const section = v.container.querySelector("[data-test-inspector] [data-declared-observed]") as HTMLElement;
    expect(section.textContent).toContain("Declared and observed");
    expect(section.textContent).toContain("M");
    expect(section.textContent).toContain("R");
    const none = mountView(DeploymentView, "/atlas/deployment", deploymentSet());
    expect(none.container.querySelector("[data-test-inspector] [data-declared-observed]")).toBeNull();
  });
});

// @vitest-environment jsdom
import { fireEvent, render, waitFor, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { defaultFactsFilter, type FactsFilter } from "@agentshub/core/facts/filter";
import { fakeHub } from "../tasks/fakeHub";
import { FactTree, type TreeSel } from "./FactTree";

const orbit = { id: "P-OA", key: "OA", name: "Orbit API", colourSlot: 2, work: true, confirmed: true };
const sandbox = { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true };

const card = (id: string, slug: string, facts: number, o: Partial<Record<string, unknown>> = {}) => ({
  id,
  rowId: Number(id.replace(/\D/g, "")) || 1,
  slug,
  realPath: `C:/memory/${slug}.md`,
  type: "PROJECT",
  facts,
  stale: 0,
  differs: false,
  work: true,
  orgName: "Acme",
  owner: "FILE",
  project: orbit,
  ...o,
});

const counts = (byGroup: Record<string, number>) => ({
  total: Object.values(byGroup).reduce((a, b) => a + b, 0),
  byGroup: Object.entries(byGroup).map(([group, count]) => ({ group, count })),
  stale: 0,
  needsCheck: 0,
  conflicts: 0,
  fileOwned: 0,
  personalShown: byGroup.PERSONAL ?? 0,
  retired: 0,
});

const workAnswer = {
  data: {
    memoryCards: {
      totalCount: 3,
      items: [card("C1", "orbit-notes", 7), card("C2", "hand-edited", 3, { differs: true }), card("C3", "org-wide", 4, { project: null })],
    },
    factCounts: counts({ OWN: 12, ORGANISATION: 4, PERSONAL: 13 }),
  },
};

const personalAnswer = {
  data: {
    memoryCards: { totalCount: 1, items: [card("C9", "sandbox", 17, { project: sandbox, work: false, orgName: "Personal" })] },
    factCounts: counts({ OWN: 18, EVERYWHERE: 1 }),
  },
};

let hub: ReturnType<typeof fakeHub>;
beforeEach(() => {
  hub = fakeHub({ FactTreeQuery: () => workAnswer });
});

const node = (c: HTMLElement, id: string) => c.querySelector<HTMLElement>(`[data-node="${id}"]`);
const countOf = (c: HTMLElement, id: string) => node(c, id)?.querySelector(".ah-badge")?.textContent ?? null;

function mount(filter: FactsFilter, onSelect = vi.fn<(s: TreeSel) => void>()) {
  const r = render(<FactTree scope={filter.scope} filter={filter} selected={null} onSelect={onSelect} />, { wrapper: hub.wrapper });
  return { ...r, onSelect };
}

describe("FactTree", () => {
  it("tree counts = factCounts", async () => {
    const { container } = mount(defaultFactsFilter("OA"));
    await waitFor(() => expect(node(container, "c:C1")).not.toBeNull());
    // A card's count is its `memoryCards` facts; the project's is `byGroup.own`, never the total.
    expect(countOf(container, "c:C1")).toBe("7");
    expect(countOf(container, "c:C2")).toBe("3");
    expect(countOf(container, "p:OA")).toBe("12");
    expect(countOf(container, "o:Acme")).toBe("4");
    const sent = hub.named("FactTreeQuery")[0]!.variables;
    expect(sent.scope).toEqual({ project: "OA" });
    expect(sent.filter).toMatchObject({ scope: { project: "OA" }, personal: true });
  });

  it("differs chip on a hand-edited card", async () => {
    const { container } = mount(defaultFactsFilter("OA"));
    await waitFor(() => expect(node(container, "c:C2")).not.toBeNull());
    const chip = within(node(container, "c:C2")!).getByText("differs").closest(".ah-chip");
    expect(chip?.className).toContain("ah-chip--warning");
    expect(within(node(container, "c:C1")!).queryByText("differs")).toBeNull();
  });

  it("the organisation memory sits under the projects with the Work marker; a work project has no Everywhere", async () => {
    const { container } = mount(defaultFactsFilter("OA"));
    await waitFor(() => expect(node(container, "o:Acme")).not.toBeNull());
    expect(within(node(container, "o:Acme")!).getByText("Work")).toBeTruthy();
    const ids = [...container.querySelectorAll("[data-node]")].map((e) => e.getAttribute("data-node"));
    expect(ids).toEqual(["p:OA", "c:C1", "c:C2", "o:Acme", "c:C3", "import", "directories"]);
  });

  it("the organisation node shows whenever the organisation group counts, named after the scope's organisation", async () => {
    hub = fakeHub({
      FactTreeQuery: () => ({ data: { memoryCards: { totalCount: 1, items: [card("C1", "orbit-notes", 7)] }, factCounts: counts({ OWN: 7, ORGANISATION: 2 }) } }),
    });
    const { container } = mount(defaultFactsFilter("OA"));
    await waitFor(() => expect(node(container, "o:Acme")).not.toBeNull());
    expect(countOf(container, "o:Acme")).toBe("2");
    expect(node(container, "o:Acme")!.getAttribute("aria-expanded")).toBeNull();
  });

  it("no organisation node without a name: no card names the organisation", async () => {
    hub = fakeHub({ FactTreeQuery: () => ({ data: { memoryCards: { totalCount: 0, items: [] }, factCounts: counts({ OWN: 3, ORGANISATION: 2 }) } }) });
    const { container } = mount(defaultFactsFilter("OA"));
    await waitFor(() => expect(node(container, "p:OA")).not.toBeNull());
    expect([...container.querySelectorAll("[data-node^='o:']")]).toEqual([]);
  });

  it("a personal project shows Everywhere with its count, then Import review and Directories", async () => {
    hub = fakeHub({ FactTreeQuery: () => personalAnswer });
    const { container } = mount(defaultFactsFilter("DEMO"));
    await waitFor(() => expect(node(container, "everywhere")).not.toBeNull());
    expect(countOf(container, "p:DEMO")).toBe("18");
    expect(countOf(container, "everywhere")).toBe("1");
    expect(node(container, "import")?.textContent).toContain("Import review");
    expect(node(container, "directories")?.textContent).toContain("Directories");
  });

  it("a pick names what was picked", async () => {
    const { container, onSelect } = mount(defaultFactsFilter("OA"));
    await waitFor(() => expect(node(container, "c:C1")).not.toBeNull());
    fireEvent.click(node(container, "c:C1")!);
    fireEvent.click(node(container, "import")!);
    fireEvent.click(node(container, "o:Acme")!);
    expect(onSelect.mock.calls.map((c) => c[0])).toEqual([{ kind: "card", id: "C1" }, { kind: "import" }, { kind: "org", name: "Acme" }]);
  });
});

// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { location$, navigate, placeOf } from "../routes";
import { screenFor } from "../shell/Shell";
import { changeBus } from "../shell/changeBus";
import { CommandPalette } from "../shell/CommandPalette";
import { paletteSources, registeredGroups } from "../shell/palette";
import { projectList } from "../shell/ProjectSwitcher";
import { withScope } from "../shell/Toolbar";
import { fakeHub, type HubHandlers } from "../tasks/fakeHub";
import { closeFactTab, factTabs } from "./tabs";
import { FactsScreen } from "./FactsScreen";

const sandbox = { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true };
const projectsAnswer = { data: { projects: { edges: [{ node: sandbox }], pageInfo: { hasNextPage: false } } } };
const treeAnswer = {
  data: {
    memoryCards: {
      totalCount: 1,
      items: [{ id: "C1", rowId: 1, slug: "sandbox-notes", realPath: "C:/m/sandbox-notes.md", type: "PROJECT", facts: 2, stale: 1, differs: false, work: false, orgName: "Personal", owner: "FILE", project: sandbox }],
    },
    factCounts: { total: 2, byGroup: [{ group: "OWN", count: 2 }], stale: 1, needsCheck: 0, conflicts: 0, fileOwned: 2, personalShown: 0, retired: 0 },
  },
};
const fact311 = {
  id: "RmFjdDpGLTMxMQ==",
  rowId: 311,
  displayId: "F-311",
  type: "PROJECT",
  kind: null,
  text: "The hub listens on port 18960.",
  why: null,
  howToApply: null,
  orgName: "Personal",
  work: false,
  project: sandbox,
  source: { kind: "file", ref: "deploy/hub.json" },
  verifiedAt: "2026-10-01T08:00:00Z",
  freshness: "CHECK",
  staleReasons: ["deploy/hub.json changed in 3f2a1c0"],
  needsCheck: false,
  checkId: null,
  owner: "FILE",
  fileOwnedPath: "C:/m/sandbox-notes.md",
  cardCount: 1,
  cards: [{ id: "C1", slug: "sandbox-notes" }],
  retireReason: null,
};

let hub: ReturnType<typeof fakeHub>;
const handlers = (enabled = true): HubHandlers => ({
  FactsScreenQuery: () => ({ data: { memoryEnabled: enabled } }),
  FactTreeQuery: () => treeAnswer,
  ProjectSwitcherQuery: () => projectsAnswer,
  FactInspectorQuery: (v) => ({ data: { fact: v.displayId === "F-311" ? fact311 : null } }),
});

beforeEach(() => {
  projectList.set(null);
  hub = fakeHub(handlers());
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});
afterEach(() => {
  navigate("/", true);
  for (const x of factTabs.get().open) closeFactTab(x.id);
});

function PaletteHost() {
  const [open, setOpen] = useState(true);
  const [query, setQuery] = useState("");
  return <CommandPalette open={open} onOpenChange={setOpen} query={query} onQuery={setQuery} groups={registeredGroups(paletteSources.get(), query)} />;
}

function renderAt(loc: string) {
  navigate(loc, true);
  return render(
    <FactsScreen place={placeOf(loc)}>
      {(s) => (
        <div>
          {s.left}
          {s.main}
          {s.right}
        </div>
      )}
    </FactsScreen>,
    { wrapper: hub.wrapper },
  );
}

describe("FactsScreen", () => {
  it("the Facts place shows the Facts screen", () => {
    expect(screenFor(placeOf("/facts"))).toBe(FactsScreen);
    for (const p of ["/facts/F-311", "/facts/card/C1", "/facts/import", "/facts/directories"]) expect(placeOf(p).id).toBe("facts");
  });

  it("F-311 in the palette opens its card", async () => {
    renderAt("/facts?project=DEMO");
    await screen.findByRole("tree");
    // The task jump registers first, as in Shell.
    render(<PaletteHost />);
    await userEvent.type(await screen.findByRole("combobox"), "F-311");
    expect(screen.getAllByRole("menuitem")[0]!.textContent).toBe("Open fact F-311");
    await userEvent.keyboard("{Enter}");
    expect(location$.get()).toBe("/facts/F-311?project=DEMO");
    await waitFor(() => expect(factTabs.get()).toEqual({ open: [{ id: "F-311", preview: false }], active: "F-311" }));
    expect(screen.getByRole("tab", { name: "F-311" }).getAttribute("aria-selected")).toBe("true");
    expect(await screen.findByText("The hub listens on port 18960.")).toBeTruthy();
  });

  it("F-0 and an id of no fact offer no fact jump; a task id is no jump (the task search offers the task it found)", () => {
    const jump = (q: string) =>
      registeredGroups(paletteSources.get(), q)
        .flatMap((g) => g.items)
        .map((i) => i.id);
    expect(jump("F-0").filter((id) => id.startsWith("open-fact:"))).toEqual([]);
    expect(jump("F-311").filter((id) => id.startsWith("open-task:"))).toEqual([]);
    expect(jump("DEMO-142").filter((id) => id.startsWith("open-"))).toEqual([]);
  });

  it("an id that is not a fact's offers nothing", () => {
    const items = registeredGroups(paletteSources.get(), "F-31x").flatMap((g) => g.items);
    expect(items.filter((i) => i.id.startsWith("open-fact:"))).toEqual([]);
  });

  it("Facts at All projects is the personal scope", async () => {
    const { container } = renderAt("/facts");
    await waitFor(() => expect(hub.named("FactTreeQuery")).toHaveLength(1));
    const sent = hub.named("FactTreeQuery")[0]!.variables;
    expect(sent.scope).toEqual({});
    expect((sent.filter as { scope: unknown }).scope).toEqual({});
    await waitFor(() => expect(container.querySelector('[data-node="personal"]')?.textContent).toContain("Personal memory"));
  });

  it("the toolbar's org=personal at All projects is the personal scope, and a pick keeps the toolbar's org", async () => {
    const { container } = renderAt("/facts?org=personal");
    await waitFor(() => expect(hub.named("FactTreeQuery")).toHaveLength(1));
    expect(hub.named("FactTreeQuery")[0]!.variables.scope).toEqual({});
    const card = await waitFor(() => container.querySelector<HTMLElement>('[data-node="c:C1"]')!);
    act(() => card.click());
    expect(new URLSearchParams(location$.get().split("?")[1]).get("org")).toBe("personal");
    expect(new URLSearchParams(location$.get().split("?")[1]).get("card")).toBe("C1");
  });

  it("org=work never becomes a scope; memory=<name> is the organisation's", async () => {
    renderAt("/facts?org=work");
    await waitFor(() => expect(hub.named("FactTreeQuery")).toHaveLength(1));
    expect(hub.named("FactTreeQuery")[0]!.variables.scope).toEqual({});
    act(() => navigate("/facts?memory=Acme"));
    await waitFor(() => expect(hub.named("FactTreeQuery")).toHaveLength(2));
    expect(hub.named("FactTreeQuery")[1]!.variables.scope).toEqual({ org: "Acme" });
  });

  it("a refetch reads the tree and the inspector's fact again", async () => {
    renderAt("/facts?project=DEMO&fact=F-311");
    await screen.findByText("The hub listens on port 18960.");
    const tree = hub.named("FactTreeQuery").length;
    const inspector = hub.named("FactInspectorQuery").length;
    act(() => changeBus.emit({ seq: 90, truncated: true, entity: null, entityId: null, op: null, at: null, agent: null, session: null }));
    await waitFor(() => expect(hub.named("FactInspectorQuery").length).toBe(inspector + 1));
    expect(hub.named("FactTreeQuery").length).toBe(tree + 1);
  });

  it("a toolbar pick of a project or a mode wins over an organisation scope opened from the tree", async () => {
    renderAt("/facts?memory=Acme");
    await waitFor(() => expect(hub.named("FactTreeQuery")[0]?.variables.scope).toEqual({ org: "Acme" }));
    act(() => navigate(withScope(location$.get(), null, "personal")));
    await waitFor(() => expect(location$.get()).toBe("/facts?org=personal"));
    act(() => navigate("/facts?memory=Acme&org=personal"));
    act(() => navigate(withScope(location$.get(), "DEMO", "personal")));
    await waitFor(() => expect(location$.get()).toBe("/facts?project=DEMO&org=personal"));
    expect(hub.named("FactTreeQuery").at(-1)!.variables.scope).toEqual({ project: "DEMO" });
  });

  it("a failed refetch keeps the fact on screen and says it was not updated", async () => {
    let reads = 0;
    hub = fakeHub({ ...handlers(), FactInspectorQuery: (v) => (++reads > 1 ? new Response("", { status: 500 }) : { data: { fact: v.displayId === "F-311" ? fact311 : null } }) });
    renderAt("/facts?project=DEMO&fact=F-311");
    const inspector = await screen.findByRole("region", { name: "Inspector" });
    await within(inspector).findByText("The hub listens on port 18960.");
    act(() => changeBus.emit({ seq: 91, truncated: true, entity: null, entityId: null, op: null, at: null, agent: null, session: null }));
    expect(await within(inspector).findByText("Not updated: the hub did not answer. This is what was read before.")).toBeTruthy();
    expect(within(inspector).getByText("The hub listens on port 18960.")).toBeTruthy();
    expect(within(inspector).queryByText("F-311 could not be read.")).toBeNull();
  });

  it("memory off shows the empty state naming Memory:Enabled", async () => {
    hub = fakeHub(handlers(false));
    const { container } = renderAt("/facts?project=DEMO");
    expect(await screen.findByText("Memory is not enabled on this hub", { selector: ".ah-emptystate__title" })).toBeTruthy();
    expect(container.querySelector(".ah-emptystate .ah-code")!.textContent).toContain("aghub install --enable Graph,Memory --apply");
    expect(screen.getByText("Nothing to inspect: the hub keeps no facts.")).toBeTruthy();
    expect(container.querySelector(".ah-island__footer")!.textContent).toBe("Memory is not enabled on this hub");
    expect(container.querySelector(".ah-badge--new")).toBeNull();
    expect(container.textContent).toContain("Memory:Enabled");
    expect(container.textContent).toContain("machine config");
    expect(container.textContent).not.toContain("facts.config.json");
    const nav = screen.getByRole("region", { name: "Memory" });
    expect(nav.textContent).toContain("Memory is not enabled on this hub");
    expect(within(nav).queryByRole("tree")).toBeNull();
    expect(hub.named("FactTreeQuery")).toEqual([]);
    expect(hub.named("FactInspectorQuery")).toEqual([]);
  });

  it("each Facts path opens its tab", async () => {
    renderAt("/facts/import?project=DEMO");
    await waitFor(() => expect(factTabs.get().active).toBe("import"));
    expect(screen.getByRole("tab", { name: "Import review" }).getAttribute("aria-selected")).toBe("true");
    act(() => navigate("/facts/card/C1?project=DEMO"));
    await waitFor(() => expect(factTabs.get().active).toBe("card:C1"));
    act(() => navigate("/facts/directories?project=DEMO"));
    await waitFor(() => expect(factTabs.get().active).toBe("directories"));
    act(() => navigate("/facts?project=DEMO"));
    await waitFor(() => expect(factTabs.get().active).toBe("facts"));
  });

  it("the inspector shows the selected fact: its state, the reason and file-owned; the right column holds it alone", async () => {
    renderAt("/facts?project=DEMO&fact=F-311");
    const inspector = await screen.findByRole("region", { name: "Inspector" });
    await within(inspector).findByText("The hub listens on port 18960.");
    expect(within(inspector).getByText("check")).toBeTruthy();
    expect(within(inspector).getByText("deploy/hub.json changed in 3f2a1c0")).toBeTruthy();
    expect(within(inspector).getByText("file-owned")).toBeTruthy();
    expect(screen.queryByRole("region", { name: "Activity" })).toBeNull();
    expect(hub.named("FactInspectorQuery")[0]!.variables).toEqual({ displayId: "F-311", scope: { project: "DEMO" } });
  });

  it("the Source block shows the kind, the whole path and copies it; Copied only on a real copy", async () => {
    const copy = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: copy } });
    renderAt("/facts?project=DEMO&fact=F-311");
    const inspector = await screen.findByRole("region", { name: "Inspector" });
    const block = await within(inspector).findByRole("region", { name: "Source" });
    expect(block.querySelector(".ah-facts__sourcekind")!.textContent).toBe("file and line");
    expect(block.querySelector(".ah-path")!.textContent).toContain("deploy/hub.json");
    fireEvent.click(within(block).getByRole("button", { name: "Copy path" }));
    expect(copy).toHaveBeenCalledWith("deploy/hub.json");
    await within(block).findByText("Copied");
  });

  it("a blocked clipboard says Not copied, never Copied", async () => {
    const copy = vi.fn(() => Promise.reject(new Error("denied")));
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: copy } });
    renderAt("/facts?project=DEMO&fact=F-311");
    const inspector = await screen.findByRole("region", { name: "Inspector" });
    const block = await within(inspector).findByRole("region", { name: "Source" });
    fireEvent.click(within(block).getByRole("button", { name: "Copy path" }));
    await within(block).findByText("Not copied");
    expect(within(block).queryByText("Copied")).toBeNull();
  });
});

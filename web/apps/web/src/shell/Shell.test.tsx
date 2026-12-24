// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { location$, navigate } from "../routes";
import { session, useStore } from "../state";
import { fakeHub } from "../tasks/fakeHub";
import { Shell } from "./Shell";

const status = { version: "1.0", backup: { lastVerifiedAt: null, ok: true, error: null }, queue: { waiting: 0, rejected: 0 }, workers: [], eco: null, lastSeq: 0 };

function Site() {
  return <Shell location={useStore(location$)} />;
}

function openSite(at: string, agentUsageEnabled: boolean) {
  const hub = fakeHub({
    ShellDataQuery: () => ({
      data: {
        viewer: { name: "owner", readOnlyUntil: null, agent: null, agentSession: null, linkMadeAt: null, linkMadeBy: null },
        hubStatus: status,
        agentUsageEnabled,
        projects: { edges: [], pageInfo: { hasNextPage: false } },
      },
    }),
    ShellDataStatusQuery: () => ({ data: { hubStatus: status } }),
    useAgentUsageQuery: () => ({ data: { agentUsage: { state: "MISSING", generated: null, ageSeconds: null, error: null, sources: [], runs: [], quotas: [], credits: [], down: [] } } }),
  });
  navigate(at, true);
  render(<Site />, { wrapper: hub.wrapper });
  return hub;
}

const placeNames = async () =>
  within(await screen.findByRole("navigation", { name: "Tool windows" }))
    .getAllByRole("button")
    .map((b) => b.getAttribute("aria-label"));

beforeEach(() => {
  window.matchMedia = vi.fn(() => ({ matches: false }) as MediaQueryList);
  session.set("unknown");
});

describe("an address no screen has", () => {
  it("names the address and leads back to Tasks; no place is lit", async () => {
    openSite("/nowhere/at?all=1", true);

    expect(await screen.findByRole("heading", { name: "There is no page at this address" })).toBeTruthy();
    expect(screen.getByText("/nowhere/at?all=1")).toBeTruthy();
    expect(screen.queryAllByRole("button", { pressed: true, name: "Tasks" })).toEqual([]);
    await userEvent.click(screen.getByRole("button", { name: "Open Tasks" }));

    expect(location$.get()).toBe("/tasks");
  });
});

describe("the Agents place", () => {
  it("no usage snapshot configured: not in the stripe, not in the search, Alt+5 does nothing", async () => {
    openSite("/nowhere", false);
    expect(await placeNames()).toEqual(["Tasks", "Facts", "Graph", "Atlas", "Settings"]);

    fireEvent.keyDown(window, { key: "5", code: "Digit5", altKey: true });
    expect(location$.get()).toBe("/nowhere");
    fireEvent.keyDown(window, { key: "k", code: "KeyK", ctrlKey: true });

    const places = (await screen.findAllByRole("menuitem")).map((i) => i.textContent);
    expect(places.some((p) => p.startsWith("Atlas"))).toBe(true);
    expect(places.some((p) => p.startsWith("Agents"))).toBe(false);
  });

  it("its address on such a hub names the missing setting and reads no usage", async () => {
    const hub = openSite("/agents", false);

    expect(await screen.findByRole("heading", { name: "Agent usage is not set up on this hub" })).toBeTruthy();
    expect(screen.getByText(/AgentUsage:Snapshot/)).toBeTruthy();
    expect(screen.getByText(/--agent-usage-snapshot/)).toBeTruthy();
    expect(screen.getByText(/in the directory of the Agents Hub checkout\. The command also upgrades the hub/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Refresh" })).toBeNull();
    expect(hub.named("useAgentUsageQuery")).toEqual([]);
  });

  it("a configured hub keeps the place and the page, the file written yet or not", async () => {
    openSite("/agents", true);

    expect(await placeNames()).toEqual(["Tasks", "Facts", "Graph", "Atlas", "Agents", "Settings"]);
    expect(await screen.findByRole("heading", { name: "No usage snapshot yet" })).toBeTruthy();
  });
});

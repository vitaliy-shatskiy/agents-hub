// @vitest-environment jsdom
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { placeOf } from "../routes";
import { setReadOnly } from "../shell/readOnly";
import { screenFor } from "../shell/Shell";
import { fakeHub, type HubHandlers } from "../tasks/fakeHub";
import { AgentsScreen } from "./AgentsScreen";
import { periodStart } from "./useAgentUsageQuery";

const now = new Date();
const daysAgo = (n: number) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - n, 12).toISOString();
const generated = "2026-10-12T09:30:00Z";
const tokens = (i: number, o: number, r = 0, w = 0) => ({ in: i, out: o, cacheRead: r, cacheWrite: w });
const run = (o: { class: string; model: string; effort?: string | null; status?: string; costUsd?: number; costEstimated?: boolean; ts?: string; tokens?: ReturnType<typeof tokens> | null }) => ({
  ts: now.toISOString(),
  effort: null,
  harness: null,
  status: "ok",
  costUsd: 0,
  costEstimated: false,
  tokens: tokens(100, 10),
  seconds: 12.5,
  project: null,
  ...o,
});

const runs = [
  run({ class: "claude", model: "sonnet", effort: "high", costUsd: 0.3, costEstimated: true, tokens: tokens(1000, 200, 5000) }),
  run({ class: "claude", model: "sonnet", effort: "high", status: "failed", costUsd: 0.1 }),
  run({ class: "claude", model: "opus", costUsd: 1, ts: daysAgo(2) }),
  run({ class: "local", model: "qwen", status: "timeout", ts: daysAgo(1) }),
  run({ class: "local", model: "qwen", ts: daysAgo(1) }),
  run({ class: "3p", model: "gpt-oss", status: "no_answer" }),
  run({ class: "credit", model: "haiku", effort: "low", status: "error", costUsd: 0.05, ts: daysAgo(3) }),
  run({ class: "credit", model: "haiku", effort: "low", costUsd: 0.15, ts: daysAgo(3) }),
];
const usage = (over: Record<string, unknown> = {}) => ({
  state: "OK",
  generated,
  ageSeconds: 720,
  error: null,
  sources: [{ name: "self-audit", ok: true, rows: 3, skipped: null, error: null }],
  runs,
  quotas: [
    { pool: "openrouter-free", usedToday: 12, limitToday: 50, spent: false },
    { pool: "gemini-free", usedToday: 100, limitToday: 100, spent: true },
  ],
  credits: [{ account: "promo", grantUsd: 100, spentUsd: 40, leftUsdEstimate: 60, granted: "2026-10-01T00:00:00Z", expires: "2026-11-30T00:00:00Z", paceUsdPerDayNeeded: 2 }],
  down: [{ class: "local", reason: "connection refused", lastSeen: "2026-10-12T09:00:00Z" }],
  ...over,
});
const empty = (state: string, error: string | null = null) => usage({ state, generated: null, ageSeconds: null, error, sources: [], runs: [], quotas: [], credits: [], down: [] });

let hub: ReturnType<typeof fakeHub>;
const serve = (handlers: HubHandlers) => (hub = fakeHub(handlers));

beforeEach(() => serve({ useAgentUsageQuery: () => ({ data: { agentUsage: usage() } }) }));

function renderAgents() {
  return render(<AgentsScreen place={placeOf("/agents")}>{(s) => <div>{s.main}</div>}</AgentsScreen>, { wrapper: hub.wrapper });
}

const total = (c: HTMLElement, name: string) => c.querySelector<HTMLElement>(`[data-total="${name}"] dd`)!;
const cells = (row: Element) => [...row.querySelectorAll("td")].map((td) => td.textContent.trim());

describe("AgentsScreen", () => {
  it("the Agents place shows the Agents screen", () => {
    expect(screenFor(placeOf("/agents"))).toBe(AgentsScreen);
  });

  it("renders every panel for the period", async () => {
    const { container } = renderAgents();
    await screen.findByRole("table", { name: "Runs by class, model and effort" });
    expect(hub.named("useAgentUsageQuery").map((c) => c.variables)).toEqual([{ from: periodStart("7d", new Date()).toISOString(), to: null }]);

    expect(total(container, "runs").textContent).toBe("8");
    expect(total(container, "cost").textContent).toBe("$1.60est.");
    expect(within(total(container, "cost")).getByText("est.").getAttribute("title")).toBe("Holds estimated costs");
    expect(total(container, "tokens").textContent).toContain("7K");
    expect(total(container, "tokens").textContent).toContain("in 1.7K, out 270, cache read 5K, cache write 0");

    const table = screen.getByRole("table", { name: "Runs by class, model and effort" });
    expect([...table.querySelectorAll("tbody")].map((b) => b.getAttribute("data-class"))).toEqual(["claude", "local", "3p", "credit"]);
    const claude = table.querySelector('tbody[data-class="claude"]')!;
    expect(claude.querySelector(".ah-table__group")!.textContent).toBe("Claude3");
    expect([...claude.querySelectorAll("tr[data-row]")].map((r) => r.getAttribute("data-row"))).toEqual(["opus|", "sonnet|high"]);
    expect(cells(claude.querySelector('tr[data-row="opus|"]')!)).toEqual(["opus", "default", "1", "$1.00", "$1.00", "$1.00", "110", "0"]);
    expect(cells(claude.querySelector('tr[data-row="sonnet|high"]')!)).toEqual(["sonnet", "high", "2", "$0.20 est.", "$0.20 est.", "$0.30 est.", "6.3K", "1 ($0.10)"]);

    const runsChart = screen.getByRole("figure", { name: "Runs per day" });
    const costChart = screen.getByRole("figure", { name: "Cost per day" });
    expect(within(runsChart).getAllByRole("img")).toHaveLength(7);
    expect(within(costChart).getAllByRole("img")).toHaveLength(7);
    const today = formatDate(now);
    expect(within(runsChart).getByRole("img", { name: `${today}: 3 (Claude 2, 3p 1)` })).toBeTruthy();
    expect(within(costChart).getByRole("img", { name: `${formatDate(new Date(daysAgo(3)))}: $0.20 (Credit $0.20)` })).toBeTruthy();
    expect(
      within(screen.getByRole("list", { name: "Classes" }))
        .getAllByRole("listitem")
        .map((i) => i.textContent),
    ).toEqual(["Claude", "Local", "3p", "Credit"]);

    const quotas = screen.getByRole("table", { name: "Quotas today" });
    expect(cells(quotas.querySelector('tr[data-pool="openrouter-free"]')!)).toEqual(["openrouter-free", "12 / 50", "left"]);
    expect(cells(quotas.querySelector('tr[data-pool="gemini-free"]')!)).toEqual(["gemini-free", "100 / 100", "spent"]);

    const credits = screen.getByRole("table", { name: "Credits" });
    expect(within(credits).getByRole("columnheader", { name: "Left (estimate)" })).toBeTruthy();
    expect(cells(credits.querySelector('tr[data-account="promo"]')!)).toEqual(["promo", "$100.00", "$40.00", "~$60.00", "$2.00/day", formatDate(new Date("2026-11-30T00:00:00Z"))]);
    expect(screen.getByText(/an estimate until the platform balance can be read/)).toBeTruthy();

    const down = screen.getByRole("table", { name: "Down now" });
    expect(cells(down.querySelector('tr[data-down="local"]')!)).toEqual(["Local", "connection refused", formatDateTime(new Date("2026-10-12T09:00:00Z"))]);
    expect(container.querySelector('[data-agents="age"]')!.textContent).toBe(`Snapshot from ${formatDateTime(new Date(generated))}, 12 min old`);
    expect(container.querySelector('[data-agents="stale"]')).toBeNull();

    await userEvent.click(screen.getByRole("radio", { name: "Today" }));
    await waitFor(() => expect(hub.named("useAgentUsageQuery")).toHaveLength(2));
    expect(hub.named("useAgentUsageQuery")[1]!.variables).toEqual({ from: periodStart("today", new Date()).toISOString(), to: null });
    await waitFor(() => expect(within(screen.getByRole("figure", { name: "Runs per day" })).getAllByRole("img")).toHaveLength(1));
  });

  it("failed runs and their cost per class", async () => {
    const { container } = renderAgents();
    await screen.findByRole("table", { name: "Runs by class, model and effort" });
    const failed = total(container, "failed");
    expect(within(failed).getByText("cost $0.15")).toBeTruthy();
    expect(within(failed).queryByText("est.")).toBeNull();
    expect(failed.querySelector(".ah-agents__value")!.firstChild!.textContent).toBe("4");
    expect([...failed.querySelectorAll("li")].map((li) => li.textContent)).toEqual(["Claude: 1 failed, $0.10", "Local: 1 failed, $0.00", "3p: 1 failed, $0.00", "Credit: 1 failed, $0.05"]);
    const table = screen.getByRole("table", { name: "Runs by class, model and effort" });
    expect(cells(table.querySelector('tbody[data-class="credit"] tr[data-row="haiku|low"]')!).at(-1)).toBe("1 ($0.05)");
    expect(cells(table.querySelector('tbody[data-class="local"] tr[data-row="qwen|"]')!).at(-1)).toBe("1 ($0.00)");

    await userEvent.click(screen.getByRole("radio", { name: "Credit" }));
    expect([...total(container, "failed").querySelectorAll("li")].map((li) => li.textContent)).toEqual(["Credit: 1 failed, $0.05"]);
    expect(total(container, "runs").textContent).toBe("2");
    expect(screen.getByText("Every class answers.")).toBeTruthy();
  });

  it("a period without failures says none failed", async () => {
    serve({ useAgentUsageQuery: () => ({ data: { agentUsage: usage({ runs: [runs[0]] }) } }) });
    const { container } = renderAgents();
    await screen.findByRole("table", { name: "Runs by class, model and effort" });
    expect(total(container, "failed").textContent).toBe("0none failed");
  });

  it("a failed run with an estimated cost marks the failed cost est.", async () => {
    serve({ useAgentUsageQuery: () => ({ data: { agentUsage: usage({ runs: [run({ class: "claude", model: "sonnet", status: "failed", costUsd: 0.4, costEstimated: true })] }) } }) });
    const { container } = renderAgents();
    await screen.findByRole("table", { name: "Runs by class, model and effort" });
    expect(total(container, "failed").querySelector(".ah-agents__value")!.textContent).toBe("1cost $0.40est.");
  });

  it("a page loaded before local midnight: Refresh after it sends the new day as the period start", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    try {
      vi.setSystemTime(new Date(2026, 9, 12, 23, 58));
      serve({
        useAgentUsageQuery: () => ({ data: { agentUsage: usage() } }),
        useAgentUsageQueryRefreshMutation: () => ({ data: { refreshAgentUsage: { usage: usage(), error: null } } }),
      });
      renderAgents();
      await screen.findByRole("table", { name: "Runs by class, model and effort" });
      await userEvent.click(screen.getByRole("radio", { name: "Today" }));
      await waitFor(() => expect(hub.named("useAgentUsageQuery")).toHaveLength(2));
      expect(hub.named("useAgentUsageQuery")[1]!.variables).toEqual({ from: new Date(2026, 9, 12).toISOString(), to: null });

      vi.setSystemTime(new Date(2026, 9, 13, 0, 5));
      await userEvent.click(screen.getByRole("button", { name: "Refresh" }));
      await waitFor(() => expect(hub.named("useAgentUsageQueryRefreshMutation")).toHaveLength(1));
      expect(hub.named("useAgentUsageQueryRefreshMutation")[0]!.variables).toEqual({ from: new Date(2026, 9, 13).toISOString(), to: null });
      await waitFor(() =>
        expect(
          within(screen.getByRole("figure", { name: "Runs per day" }))
            .getAllByRole("img")
            .map((d) => d.getAttribute("data-day")),
        ).toEqual([formatDate(new Date(2026, 9, 13))]),
      );
    } finally {
      vi.useRealTimers();
    }
  });

  it("MISSING: an empty state with Refresh, never an error page; Refresh runs the exporter and shows its snapshot", async () => {
    serve({
      useAgentUsageQuery: () => ({ data: { agentUsage: empty("MISSING") } }),
      useAgentUsageQueryRefreshMutation: () => ({ data: { refreshAgentUsage: { usage: usage(), error: null } } }),
    });
    const { container } = renderAgents();
    expect(await screen.findByRole("heading", { name: "No usage snapshot yet" })).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
    expect(container.querySelector('[data-agents="age"]')!.textContent).toBe("No snapshot");
    await userEvent.click(within(container.querySelector<HTMLElement>(".ah-emptystate")!).getByRole("button", { name: "Refresh" }));
    expect(await screen.findByRole("table", { name: "Runs by class, model and effort" })).toBeTruthy();
    expect(hub.named("useAgentUsageQueryRefreshMutation").map((c) => c.variables)).toEqual([{ from: periodStart("7d", new Date()).toISOString(), to: null }]);
    expect(total(container, "runs").textContent).toBe("8");
  });

  it("UNREADABLE: the empty state says who has to fix the file and where it breaks, once", async () => {
    serve({ useAgentUsageQuery: () => ({ data: { agentUsage: empty("UNREADABLE", "the JSON breaks at line 1, byte 157") } }) });
    const { container } = renderAgents();
    expect(await screen.findByRole("heading", { name: "The usage snapshot cannot be read" })).toBeTruthy();
    const text = container.textContent ?? "";
    expect(text).toContain("the program that writes it");
    expect(text).toContain("Reason: the JSON breaks at line 1, byte 157.");
    expect(text.toLowerCase().split("cannot be read").length - 1).toBe(1);
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("a run without a model or a time groups as unknown and counts, outside the per-day chart", async () => {
    serve({ useAgentUsageQuery: () => ({ data: { agentUsage: usage({ runs: [...runs, { ...run({ class: "claude", model: "x" }), model: null, seconds: null, ts: null }] }) } }) });
    const { container } = renderAgents();
    await screen.findByRole("table", { name: "Runs by class, model and effort" });
    const row = container.querySelector('tr[data-row="|"]');
    expect(row?.querySelector("td")?.textContent).toBe("unknown");
    expect(total(container, "runs").textContent).toBe("9");
  });

  it("STALE: a stale badge with the age over the data; a failed refresh says why next to the old snapshot", async () => {
    serve({
      useAgentUsageQuery: () => ({ data: { agentUsage: usage({ state: "STALE", ageSeconds: 3 * 3600 + 120 }) } }),
      useAgentUsageQueryRefreshMutation: () => ({ data: { refreshAgentUsage: { usage: usage({ state: "STALE", ageSeconds: 3 * 3600 + 180 }), error: "exporter exit 2: snapshot not written" } } }),
    });
    const { container } = renderAgents();
    await screen.findByRole("table", { name: "Runs by class, model and effort" });
    const badge = container.querySelector<HTMLElement>('[data-agents="stale"]')!;
    expect(badge.textContent).toBe("Stale, 3 h old");
    expect(badge.getAttribute("title")).toBe("The snapshot is older than an hour.");
    expect(container.querySelector('[data-agents="age"]')!.textContent).toBe(`Snapshot from ${formatDateTime(new Date(generated))}, 3 h old`);

    await userEvent.click(screen.getByRole("button", { name: "Refresh" }));
    expect((await screen.findByRole("alert")).textContent).toBe("Refresh failed: exporter exit 2: snapshot not written. The previous snapshot stays.");
    expect(screen.getByRole("table", { name: "Runs by class, model and effort" })).toBeTruthy();
    expect(total(container, "runs").textContent).toBe("8");
  });

  it("a read-only agent session: Refresh is locked and sends nothing", async () => {
    setReadOnly(new Date(Date.now() + 3600_000).toISOString(), new Date());
    try {
      serve({ useAgentUsageQuery: () => ({ data: { agentUsage: empty("MISSING") } }), useAgentUsageQueryRefreshMutation: () => ({ data: null }) });
      renderAgents();
      await screen.findByRole("heading", { name: "No usage snapshot yet" });
      const buttons = screen.getAllByRole("button", { name: "Refresh" });
      expect(buttons.map((b) => b.getAttribute("aria-disabled"))).toEqual(["true", "true"]);
      await userEvent.click(buttons[0]!);
      expect(hub.named("useAgentUsageQueryRefreshMutation")).toHaveLength(0);
    } finally {
      setReadOnly(null, new Date());
    }
  });

  it("a source the exporter could not read is shown as a gap above the data", async () => {
    serve({
      useAgentUsageQuery: () => ({
        data: {
          agentUsage: usage({
            sources: [
              { name: "ledger", ok: false, rows: 0, skipped: null, error: "ENOENT" },
              { name: "external", ok: true, rows: 4, skipped: 1, error: null },
            ],
          }),
        },
      }),
    });
    renderAgents();
    expect((await screen.findByText(/Not read: ledger/)).textContent).toBe("Not read: ledger (ENOENT) external: 1 malformed line skipped");
  });
});

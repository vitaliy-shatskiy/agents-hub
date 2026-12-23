// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { fakeHub } from "../../tasks/fakeHub";
import { StaleSlot } from "./StaleSlot";

afterEach(cleanup);

const hunk = (newStart: number, newLen: number, text: string, matched: string[], collapsed: boolean, position: number) => ({
  header: `@@ -${newStart},${newLen} +${newStart},${newLen} @@`,
  text,
  lines: text.split("\n").length,
  matched,
  collapsed,
  position,
});

const commit = (i: number) => ({ hash: `${i}f2a1c0d9e8b7a6f5`.slice(0, 40), author: "Sam", at: "2026-10-08T12:30:00Z", subject: `subject ${i}` });

function change(over: Record<string, unknown> = {}) {
  return {
    path: "src/AgentsHub.Core/Indexer.cs",
    repository: "AgentsHub",
    since: "2026-10-02T08:00:00Z",
    commits: [commit(3)],
    commitsTotal: 1,
    hunks: [hunk(10, 4, " a\n-RescanMinutes = 5\n+RescanMinutes = 15\n b", ["RescanMinutes"], false, 1), hunk(40, 2, " c\n+other", [], true, 0)],
    uncommitted: [],
    diffLines: 6,
    hunksTotal: 2,
    diffCut: false,
    terms: ["RescanMinutes", "run-checks"],
    problem: null,
    ...over,
  };
}

function show(changes: unknown[]) {
  const hub = fakeHub({ StaleSlotQuery: () => ({ data: { fact: { id: "id-F-311", sourceChanges: changes } } }) });
  render(<StaleSlot displayId="F-311" scope={{ project: "DEMO" }} staleReasons={["src/AgentsHub.Core/Indexer.cs changed"]} lock={null} ways={<button type="button">Mark verified</button>} />, { wrapper: hub.wrapper });
  return hub;
}

const heads = () => [...document.querySelectorAll<HTMLButtonElement>(".ah-hunk__head")];

describe("StaleSlot", () => {
  it("the stale slot shows the commit and each hunk as a DiffHunk with its range, counts and marks", async () => {
    const hub = show([change()]);
    expect(await screen.findByText("src/AgentsHub.Core/Indexer.cs", { selector: "h4" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Copy 3f2a1c0" })).toBeTruthy();
    expect(screen.getByText("Sam")).toBeTruthy();
    expect(screen.getByText(formatDateTime(new Date("2026-10-08T12:30:00Z")))).toBeTruthy();
    expect(screen.getByText("subject 3")).toBeTruthy();
    const [first, second] = heads();
    expect(first!.textContent).toContain("lines 10-13");
    expect(within(first!).getByLabelText("1 added")).toBeTruthy();
    expect(within(first!).getByLabelText("1 removed")).toBeTruthy();
    expect(second!.textContent).toContain("lines 40-41");
    const code = document.querySelector(".ah-hunk--open .ah-hunk__code")!;
    expect([...code.querySelectorAll(".ah-code__mark")].map((m) => m.textContent)).toEqual([" ", "-", "+", " "]);
    expect(hub.named("StaleSlotQuery")).toHaveLength(1);
    expect(screen.getByText("Mark verified")).toBeTruthy();
  });

  it("with matches: matching hunks first and open with their terms as tags, the others folded and opened by Enter", async () => {
    show([change()]);
    await screen.findByText("src/AgentsHub.Core/Indexer.cs", { selector: "h4" });
    const [first, second] = heads();
    expect(first!.getAttribute("aria-expanded")).toBe("true");
    expect(within(first!).getByText("RescanMinutes")).toBeTruthy();
    expect(second!.getAttribute("aria-expanded")).toBe("false");
    second!.focus();
    await userEvent.keyboard("{Enter}");
    expect(heads()[1]!.getAttribute("aria-expanded")).toBe("true");
    await userEvent.keyboard(" ");
    expect(heads()[1]!.getAttribute("aria-expanded")).toBe("false");
  });

  it("without matches: every hunk folded and the InlineStatus names the terms it looked for", async () => {
    show([change({ hunks: [hunk(10, 4, " a\n+b", [], false, 0), hunk(40, 2, " c\n+d", [], false, 1)] })]);
    expect(await screen.findByText(/No hunk names RescanMinutes, run-checks\. The change may not touch it: open the hunks, then Mark verified, Edit or Retire/)).toBeTruthy();
    expect(heads().map((h) => h.getAttribute("aria-expanded"))).toEqual(["false", "false"]);
  });

  it('over the caps: "20 of 26 commits ... the rest are in the history of the file" and "640 changed lines in 13 hunks; 300 are shown"', async () => {
    const commits = Array.from({ length: 20 }, (_, i) => commit(i + 10));
    show([change({ commits, commitsTotal: 26, diffLines: 640, hunksTotal: 13, diffCut: true })]);
    expect(await screen.findByText("20 of 26 commits ... the rest are in the history of the file")).toBeTruthy();
    expect(screen.getByText("640 changed lines in 13 hunks; 300 are shown")).toBeTruthy();
    expect(screen.getByText("At most 20 commits and 300 diff lines are shown")).toBeTruthy();
  });

  it("the ranking line names the terms, or says git's order without any", async () => {
    show([change(), change({ path: "docs/other.md", terms: [], hunks: [hunk(1, 1, "+x", [], false, 0)] })]);
    expect(await screen.findByText("Ranked by the fact's terms: RescanMinutes, run-checks")).toBeTruthy();
    expect(screen.getByText("No names from the fact to rank by: git's order")).toBeTruthy();
  });

  it("both caps are written under the caps too", async () => {
    show([change()]);
    expect(await screen.findByText("At most 20 commits and 300 diff lines are shown")).toBeTruthy();
    expect(screen.queryByText(/of 1 commits/)).toBeNull();
    expect(screen.queryByText(/changed lines in/)).toBeNull();
  });

  it("not committed yet has its own hunks ranked the same way", async () => {
    show([change({ uncommitted: [hunk(12, 1, "+RescanMinutes = 20", ["RescanMinutes"], false, 0)] })]);
    expect(await screen.findByText("Not committed yet")).toBeTruthy();
    expect(heads()).toHaveLength(3);
    expect(heads()[2]!.getAttribute("aria-expanded")).toBe("true");
    expect(heads()[2]!.textContent).toContain("line 12");
  });

  it("a source problem shows the server's sentence, no diff", async () => {
    show([change({ problem: "not in a repository the hub knows", commits: [], hunks: [] })]);
    expect(await screen.findByText("not in a repository the hub knows")).toBeTruthy();
    expect(heads()).toEqual([]);
    expect(screen.queryByText("At most 20 commits and 300 diff lines are shown")).toBeNull();
  });

  it("a check-only reason shows the check's detail", async () => {
    show([]);
    expect(await screen.findByText("No cited file: the reason is the check's.")).toBeTruthy();
    expect(screen.getAllByText("src/AgentsHub.Core/Indexer.cs changed").length).toBeGreaterThan(0);
  });
});

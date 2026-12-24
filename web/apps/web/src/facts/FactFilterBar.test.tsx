// @vitest-environment jsdom
import { act, fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { defaultFactsFilter, factsUrl, type FactsFilter, type FactsUrl } from "@agentshub/core/facts/filter";
import { FactFilterBar, textDelayMs, type FactChipCounts } from "./FactFilterBar";

const counts: FactChipCounts = { stale: 6, needsCheck: 4, conflicts: 0, fileOwned: 14, personalShown: 13, retired: 9 };
const urlOf = (patch: Partial<FactsFilter> = {}, project: string | null = "DEMO"): FactsUrl => ({
  filter: { ...defaultFactsFilter(project), ...patch },
  selected: null,
  tab: null,
  view: null,
  asof: null,
});

function setup(patch: Partial<FactsFilter> = {}, c: FactChipCounts | null = counts, project: string | null = "DEMO", workMode = false) {
  const url = urlOf(patch, project);
  const setUrl = vi.fn<(u: FactsUrl, replace?: boolean) => void>();
  render(<FactFilterBar url={url} filter={url.filter} setUrl={setUrl} counts={c} workMode={workMode} scopeName="Demo Project" />);
  return { url, setUrl };
}
const last = (setUrl: ReturnType<typeof setup>["setUrl"]) => setUrl.mock.calls.at(-1)![0];

afterEach(() => vi.useRealTimers());

describe("FactFilterBar", () => {
  it("each chip says what it would leave", () => {
    setup();
    for (const name of ["Stale 6", "Needs check 4", "File-owned 14", "Personal: shown 13", "Retired: hidden"]) expect(screen.getByRole("button", { name })).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Conflicts/ })).toBeNull();
  });

  it("the frame's order: View, the scope (not a filter), the chips, Type, then the search field", () => {
    setup({}, { ...counts, conflicts: 1 });
    const bar = screen.getByRole("toolbar", { name: "Facts filter" });
    expect(screen.getByText("In: Demo Project").closest("button")).toBeNull();
    const names = [...bar.querySelectorAll("button, input")].map((el) => el.getAttribute("aria-label") ?? el.textContent);
    expect(names).toEqual(["Facts", "File", "Stale 6", "Needs check 4", "File-owned 14", "Conflicts 1", "Retired: hidden", "Personal: shown 13", "Type: any", "Search facts"]);
  });

  it("File is the card's file view: off until the tree picks a card", () => {
    setup();
    const file = screen.getByRole("radio", { name: "File" });
    expect(file.getAttribute("aria-disabled") ?? file.getAttribute("disabled")).not.toBeNull();
    expect(screen.getByRole("radio", { name: "Facts" }).getAttribute("aria-checked")).toBe("true");
  });

  it("File-owned shows while a directory is file-owned, and while it is on", () => {
    setup({}, { ...counts, fileOwned: 0 });
    expect(screen.queryByRole("button", { name: /^File-owned/ })).toBeNull();
  });

  it("Conflicts shows while there is one, and while it is on", () => {
    setup({}, { ...counts, conflicts: 1 });
    expect(screen.getByRole("button", { name: "Conflicts 1" })).toBeTruthy();
  });

  it("a conflict chip that is on stays so the owner can turn it off, even at zero", () => {
    setup({ conflicts: true });
    expect(screen.getByRole("button", { name: "Conflicts 0" }).getAttribute("aria-pressed")).toBe("true");
  });

  it("the off states read: Personal hidden, Retired shown N", () => {
    setup({ personal: false, retired: true });
    expect(screen.getByRole("button", { name: "Personal: hidden" }).getAttribute("aria-pressed")).toBe("false");
    expect(screen.getByRole("button", { name: "Retired: shown 9" }).getAttribute("aria-pressed")).toBe("true");
  });

  it("without counts the chips are plain words", () => {
    setup({}, null);
    expect(screen.getByRole("button", { name: "Stale" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Personal: shown" })).toBeTruthy();
  });

  it("a chip rewrites the URL through factsUrl", async () => {
    const { setUrl } = setup();
    await userEvent.click(screen.getByRole("button", { name: "Stale 6" }));
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&stale=1");
    await userEvent.click(screen.getByRole("button", { name: "Personal: shown 13" }));
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&personal=0");
    await userEvent.click(screen.getByRole("button", { name: "Retired: hidden" }));
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&retired=1");
    await userEvent.click(screen.getByRole("button", { name: "Needs check 4" }));
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&check=1");
    await userEvent.click(screen.getByRole("button", { name: "File-owned 14" }));
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&fileowned=1");
  });

  it("with Org = Work in the toolbar there is no personal chip: personal rows are hidden", () => {
    setup({}, counts, "DEMO", true);
    expect(screen.queryByRole("button", { name: /^Personal/ })).toBeNull();
    expect(screen.getByRole("button", { name: "Stale 6" })).toBeTruthy();
  });

  it("the type menu picks types and says which", async () => {
    const { setUrl } = setup();
    await userEvent.click(screen.getByRole("button", { name: "Type: any" }));
    const item = await screen.findByRole("menuitemcheckbox", { name: "feedback" });
    await userEvent.click(item);
    await userEvent.click(item);
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&type=feedback");
  });

  it("a type already chosen is named on the chip", () => {
    setup({ types: ["user", "feedback"] });
    expect(screen.getByRole("button", { name: "Type: user +1" })).toBeTruthy();
  });

  it("typing rewrites the URL after the pause, replacing the history entry", () => {
    vi.useFakeTimers();
    const { setUrl } = setup();
    fireEvent.change(screen.getByRole("searchbox", { name: "Search facts" }), { target: { value: "port" } });
    expect(setUrl).not.toHaveBeenCalled();
    act(() => void vi.advanceTimersByTime(textDelayMs));
    expect(factsUrl(last(setUrl))).toBe("?project=DEMO&q=port");
    expect(setUrl.mock.calls.at(-1)![1]).toBe(true);
  });
});

// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { ConflictField } from "./ConflictField";
import type { ProvenanceProps } from "./Note";

const owner: ProvenanceProps = { who: "owner", kind: "owner", at: "09.10.2026 10:00" };
const agent: ProvenanceProps = { who: "agent", kind: "agent", session: "s:9c1e04b7", at: "09.10.2026 10:01" };

const view = (over: Partial<Parameters<typeof ConflictField>[0]> = {}) => {
  const onChoice = vi.fn();
  const utils = render(<ConflictField field="description" mine={"a\nmine"} theirs={"a\ntheirs"} mineBy={owner} theirsBy={agent} text choice={null} onChoice={onChoice} {...over} />);
  return { onChoice, ...utils };
};

describe("ConflictField", () => {
  it("preselects nothing: no radio is checked and no side is kept", () => {
    const { container } = view();
    const radios = screen.getAllByRole("radio");
    expect(radios.every((r) => r.getAttribute("aria-checked") === "false")).toBe(true);
    expect(container.querySelector(".ah-conflict__side--chosen")).toBeNull();
    expect(container.querySelector(".ah-conflict__side--dropped")).toBeNull();
  });

  it("offers Merge for text only", () => {
    view();
    expect(screen.getByRole("radio", { name: "Merge text" })).toBeTruthy();
    view({ text: false, mine: "P1", theirs: "P3" });
    expect(screen.getAllByRole("radio", { name: "Merge text" })).toHaveLength(1);
  });

  it("the kept side gets the chosen class, the other is dimmed, and choosing only reports the choice", () => {
    const { container } = view({ choice: "theirs" });
    const sides = container.querySelectorAll(".ah-conflict__side");
    expect(sides[0]!.className).toContain("ah-conflict__side--dropped");
    expect(sides[1]!.className).toContain("ah-conflict__side--chosen");
    expect(sides[1]!.textContent).toContain("kept");
  });

  it("choosing calls onChoice with the choice and nothing else", async () => {
    const { onChoice } = view();
    await userEvent.click(screen.getByRole("radio", { name: "Take theirs" }));
    expect(onChoice).toHaveBeenCalledExactlyOnceWith("theirs");
  });

  it("marks the lines the two texts do not share on both sides", () => {
    const { container } = view();
    const sides = container.querySelectorAll(".ah-conflict__side");
    for (const s of sides) expect(s.querySelectorAll(".ah-code__line--changed")).toHaveLength(1);
  });

  it("under Merge neither side is marked and a mono textarea starts from mine", async () => {
    const onMerged = vi.fn();
    const { container } = view({ choice: "merge", onMerged });
    expect(container.querySelector(".ah-conflict__side--chosen")).toBeNull();
    expect(container.querySelector(".ah-conflict__side--dropped")).toBeNull();
    const area = screen.getByRole<HTMLTextAreaElement>("textbox");
    expect(area.value).toBe("a\nmine");
    expect(area.className).toContain("ah-textarea--mono");
    await userEvent.type(area, "!");
    expect(onMerged).toHaveBeenCalledWith("a\nmine!");
  });
});

describe("ConflictField only and labels", () => {
  it("only=theirs disables Keep mine with onlyWhy as its tooltip, hides Merge and says the reason above the field", () => {
    const { container } = view({ only: "theirs", onlyWhy: "The file wins until the directory is switched" });
    const keep = screen.getByRole<HTMLButtonElement>("radio", { name: "Keep mine" });
    expect(keep.disabled).toBe(true);
    expect(keep.getAttribute("title")).toBe("The file wins until the directory is switched");
    expect(screen.getByRole<HTMLButtonElement>("radio", { name: "Take theirs" }).disabled).toBe(false);
    expect(screen.queryByRole("radio", { name: "Merge text" })).toBeNull();
    const why = container.querySelector(".ah-conflict > .ah-field__msg") as HTMLElement;
    expect(why.textContent).toBe("The file wins until the directory is switched");
    expect(container.querySelector(".ah-conflict")!.firstElementChild).toBe(why);
  });

  it("only=mine disables Take theirs the same way; a disabled choice reports nothing and the enabled one is the tab stop", async () => {
    const { onChoice } = view({ only: "mine", onlyWhy: "Why" });
    const theirs = screen.getByRole<HTMLButtonElement>("radio", { name: "Take theirs" });
    expect(theirs.disabled).toBe(true);
    expect(theirs.getAttribute("title")).toBe("Why");
    await userEvent.click(theirs);
    expect(onChoice).not.toHaveBeenCalled();
    expect(screen.getByRole("radio", { name: "Keep mine" }).getAttribute("tabindex")).toBe("0");
    expect(theirs.getAttribute("tabindex")).toBe("-1");
  });

  it("only=theirs makes Take theirs the tab stop when nothing is chosen, and still preselects nothing", () => {
    const { container } = view({ only: "theirs" });
    expect(screen.getByRole("radio", { name: "Take theirs" }).getAttribute("tabindex")).toBe("0");
    expect(screen.getAllByRole("radio").every((r) => r.getAttribute("aria-checked") === "false")).toBe(true);
    expect(container.querySelector(".ah-conflict > .ah-field__msg")).toBeNull();
  });

  it("labels rename both sides, the three choices and the kept chip", () => {
    const labels = { mine: "Generated from facts", theirs: "File on disk", keepMine: "Keep the facts", takeTheirs: "Take the file edit", merge: "Merge by hand", kept: "applied" };
    const { container } = view({ labels, choice: "theirs" });
    expect(container.querySelectorAll(".ah-conflict__name")[0]!.textContent).toBe("Generated from facts");
    expect(container.querySelectorAll(".ah-conflict__name")[1]!.textContent).toBe("File on disk");
    expect(screen.getByRole("radio", { name: "Keep the facts" })).toBeTruthy();
    expect(screen.getByRole("radio", { name: "Take the file edit" })).toBeTruthy();
    expect(screen.getByRole("radio", { name: "Merge by hand" })).toBeTruthy();
    expect(container.querySelectorAll(".ah-conflict__side")[1]!.textContent).toContain("applied");
    expect(screen.queryByText("Keep mine")).toBeNull();
  });

  it("a label left out keeps its default", () => {
    view({ labels: { mine: "Database edit (set aside)" } });
    expect(screen.getByRole("radio", { name: "Keep mine" })).toBeTruthy();
    expect(screen.getByText("Theirs")).toBeTruthy();
  });
});

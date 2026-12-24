// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ProgressBar } from "./ProgressBar";

describe("ProgressBar", () => {
  it("determinate sets aria-valuenow and aria-valuetext from valueText, and the fill width", () => {
    const { container } = render(<ProgressBar value={0.25} label="Importing" valueText="128 of 512 files" />);
    const bar = screen.getByRole("progressbar", { name: "Importing" });
    expect(bar.getAttribute("aria-valuenow")).toBe("25");
    expect(bar.getAttribute("aria-valuetext")).toBe("128 of 512 files");
    expect((container.querySelector(".ah-progress__fill") as HTMLElement).style.width).toBe("25%");
    expect(container.querySelector(".ah-progress--indeterminate")).toBeNull();
    expect(container.querySelector(".ah-progress__value")!.textContent).toBe("128 of 512 files");
  });

  it("valueText defaults to the percentage; the value is clamped to 0..1", () => {
    render(<ProgressBar value={2} label="A" />);
    const bar = screen.getByRole("progressbar");
    expect(bar.getAttribute("aria-valuenow")).toBe("100");
    expect(bar.getAttribute("aria-valuetext")).toBe("100%");
  });

  it("no value is the indeterminate class and no aria-valuenow", () => {
    const { container } = render(<ProgressBar label="Reading" />);
    expect(container.querySelector(".ah-progress")!.className).toContain("ah-progress--indeterminate");
    const bar = screen.getByRole("progressbar", { name: "Reading" });
    expect(bar.hasAttribute("aria-valuenow")).toBe(false);
    expect(bar.hasAttribute("aria-valuetext")).toBe(false);
  });

  it("the label is always rendered, with or without a value, and inline adds its class", () => {
    const a = render(<ProgressBar label="Reading" />);
    expect(a.container.querySelector(".ah-progress__head")!.textContent).toBe("Reading");
    a.unmount();
    const b = render(<ProgressBar value={0.5} label="Writing" inline />);
    expect(b.container.querySelector(".ah-progress__head")!.textContent).toBe("Writing50%");
    expect(b.container.querySelector(".ah-progress")!.className).toContain("ah-progress--inline");
  });
});

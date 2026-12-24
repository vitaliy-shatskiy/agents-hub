// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { CodeLines } from "./CodeLines";

describe("CodeLines", () => {
  it("numbers the lines and is a named group", () => {
    const { container } = render(<CodeLines label="Body" lines={[{ text: "one" }, { text: "" }]} />);
    expect(screen.getByRole("group", { name: "Body" })).toBeTruthy();
    expect([...container.querySelectorAll(".ah-code__ln")].map((n) => n.textContent)).toEqual(["1", "2"]);
    expect(container.querySelector(".ah-code__mark")).toBeNull();
    expect(container.querySelectorAll(".ah-code__text")[1]!.textContent).toBe(" ");
  });

  it("marked lines print + - ~ and a class; unnumbered unmarked lines are plain", () => {
    const { container } = render(<CodeLines label="Diff" lines={[{ text: "a", mark: "added" }, { text: "b", mark: "removed" }, { text: "c", mark: "changed" }, { text: "d" }]} />);
    expect([...container.querySelectorAll(".ah-code__mark")].map((n) => n.textContent)).toEqual(["+", "-", "~", " "]);
    expect(container.querySelector(".ah-code__line--removed")).not.toBeNull();
    const plain = render(<CodeLines label="P" numbers={false} wrap lines={[{ text: "x" }]} />).container.querySelector(".ah-code") as HTMLElement;
    expect(plain.className).toBe("ah-code ah-code--plain ah-code--wrap");
    expect(plain.querySelector(".ah-code__ln")).toBeNull();
  });
});

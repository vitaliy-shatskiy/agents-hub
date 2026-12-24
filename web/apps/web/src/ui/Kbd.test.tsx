// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Kbd } from "./Kbd";

describe("Kbd", () => {
  it("one key is one cap", () => {
    const { container } = render(<Kbd>Esc</Kbd>);
    expect(container.querySelector(".ah-keys")).toBeNull();
    expect(container.querySelector("kbd.ah-kbd")?.textContent).toBe("Esc");
  });

  it("keys separated by a space are separate caps in one group", () => {
    const { container } = render(<Kbd>Ctrl Shift K</Kbd>);
    expect([...container.querySelectorAll(".ah-keys > .ah-kbd")].map((k) => k.textContent)).toEqual(["Ctrl", "Shift", "K"]);
  });
});

// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { AtlasFooter, atlasHints } from "./AtlasFooter";

const sizes = { text: 600, hints: 300, line: 800 };
const own = (el: Element, name: string) => el.classList.contains(name);
const props = ["offsetWidth", "scrollWidth", "clientWidth"] as const;
for (const prop of props)
  Object.defineProperty(HTMLElement.prototype, prop, {
    configurable: true,
    get(this: HTMLElement) {
      if (prop === "offsetWidth" && own(this, "ah-footline__hints")) return sizes.hints;
      if (prop === "scrollWidth" && own(this, "ah-footline__text")) return sizes.text;
      if (prop === "clientWidth" && own(this, "ah-footline")) return sizes.line;
      return 0;
    },
  });

afterEach(() => cleanup());

describe("AtlasFooter: the status line's words", () => {
  it("the level and the view totals stay two labels in the text, never 'modulesView totals'", () => {
    const r = render(
      <AtlasFooter
        parts={[
          { key: "atlas.footer.level.modules", args: {} },
          { key: "atlas.footer.totals", args: {}, totals: true },
        ]}
      />,
    );
    const text = r.container.querySelector("[data-footer-count]")?.textContent ?? "";
    expect(text).toContain("modules");
    expect(text).not.toMatch(/modulesView/);
  });
});

describe("AtlasFooter: the hints step aside for the status line", () => {
  it("off while the status and the hints do not fit the line together, on while they do; measured again when the hints change", () => {
    sizes.line = 800;
    const r = render(<AtlasFooter text="a long status line" hints={atlasHints("landscape")} />);
    const footer = r.container.querySelector("[data-atlas-footer]") as HTMLElement;
    expect(footer.hasAttribute("data-hints-off")).toBe(true);
    sizes.hints = 150;
    r.rerender(<AtlasFooter text="a long status line" hints={atlasHints("matrix")} />);
    expect(footer.hasAttribute("data-hints-off")).toBe(false);
    sizes.hints = 300;
    sizes.line = 1000;
    r.rerender(<AtlasFooter text="a long status line" hints={atlasHints("landscape")} />);
    expect(footer.hasAttribute("data-hints-off")).toBe(false);
  });
});

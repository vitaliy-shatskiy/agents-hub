// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import icons from "virtual:ah-icons";
import { Freshness } from "./Freshness";

const chip = (el: React.ReactElement) => render(el).container.querySelector(".ah-chip") as HTMLElement;
/** Compares path data: the DOM serialises a self-closing path another way. */
const drawn = (markup: string) => [...markup.matchAll(/ d="([^"]+)"/g)].map((m) => m[1]);
const iconPaths = (name: string) => {
  const set = icons[name]!;
  return drawn((set[12] ?? set[16])![1]);
};
const paths = (svg: Element) => drawn(svg.innerHTML);

describe("Freshness", () => {
  it("check shows the time icon and the word check", () => {
    const c = chip(<Freshness state="check" />);
    expect(c.className).toContain("ah-chip--fresh-check");
    expect(c.textContent).toBe("check");
    expect(paths(c.querySelector("svg.ah-icon")!)).toEqual(iconPaths("time"));
  });

  it("fresh and retired each have their word, icon and class", () => {
    const fresh = chip(<Freshness state="fresh" />);
    expect(fresh.className).toContain("ah-chip--fresh-fresh");
    expect(fresh.textContent).toBe("fresh");
    expect(paths(fresh.querySelector("svg.ah-icon")!)).toEqual(iconPaths("checkmark"));
    const retired = chip(<Freshness state="retired" />);
    expect(retired.className).toContain("ah-chip--fresh-retired");
    expect(retired.textContent).toBe("retired");
    expect(paths(retired.querySelector("svg.ah-icon")!)).toEqual(iconPaths("remove"));
  });

  it("the age is printed after the word", () => {
    expect(chip(<Freshness state="check">38 min</Freshness>).textContent).toBe("check, 38 min");
  });

  it("quiet fresh drops the fill: the quiet class, no padding or tint of its own", () => {
    const loud = chip(<Freshness state="fresh" />);
    const quiet = chip(<Freshness state="fresh" quiet />);
    expect(loud.className).not.toContain("ah-chip--quiet");
    expect(quiet.className).toContain("ah-chip--quiet");
    expect(quiet.textContent).toBe("fresh");
  });

  it("title is the tooltip text", () => {
    expect(chip(<Freshness state="check" title="Check sdk-pin last ran 30.09.2026 12:44" />).getAttribute("title")).toBe("Check sdk-pin last ran 30.09.2026 12:44");
  });
});

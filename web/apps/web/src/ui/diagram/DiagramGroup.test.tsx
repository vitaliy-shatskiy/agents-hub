// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { DiagramGroup, titleMin } from "./DiagramGroup";

const box = { x: 0, y: 20, w: 196, h: 120 };
const titleBox = { x: 12, y: 9, w: 150, h: 22 };

describe("DiagramGroup titleWidth", () => {
  it("cut: the plate takes the width given, the name ends in an ellipsis, the count is never cut, the tooltip says both", () => {
    const r = render(<DiagramGroup box={box} titleBox={titleBox} title="Instruction files" count={58} titleWidth={120} />);
    const plate = r.container.querySelector<HTMLElement>(".ah-group__title")!;
    expect(plate.classList.contains("ah-group__title--cut")).toBe(true);
    expect(plate.style.maxWidth).toBe("120px");
    expect(plate.title).toBe("Instruction files 58");
    expect(plate.querySelector(".ah-group__name")!.textContent).toBe("Instruction files");
    expect(plate.querySelector<HTMLElement>(".ah-mono")!.style.flexShrink).toBe("0");
  });

  it("the plate is never under 72 px; without titleWidth it is the layout's title box and has no tooltip", () => {
    const narrow = render(<DiagramGroup box={box} titleBox={titleBox} title="Rules" count={2} titleWidth={40} />);
    expect(narrow.container.querySelector<HTMLElement>(".ah-group__title")!.style.maxWidth).toBe(`${titleMin}px`);
    const plain = render(<DiagramGroup box={box} titleBox={titleBox} title="Rules" count={2} />);
    const plate = plain.container.querySelector<HTMLElement>(".ah-group__title")!;
    expect([plate.classList.contains("ah-group__title--cut"), plate.style.maxWidth, plate.title]).toEqual([false, "150px", ""]);
  });
});

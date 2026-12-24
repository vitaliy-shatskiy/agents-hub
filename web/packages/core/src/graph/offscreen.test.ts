import { describe, expect, it } from "vitest";
import { offscreenEnds } from "./offscreen";

// a drawn line with one end in view and the other scrolled out gets a marker at the border toward it

const node = (id: string, x: number, y: number) => ({ id, box: { x, y, w: 200, h: 52 } });
const nodes = [node("A", 100, 100), node("B", 2500, 100), node("C", 100, 1500), node("D", 400, 300)];
const view = { x: 0, y: 0, width: 1000, height: 600 };

describe("offscreenEnds", () => {
  it("given a line from a visible node to one right of the view, then one marker on the right border at the hidden end's height", () => {
    expect(offscreenEnds(nodes, [{ a: "A", b: "B" }], view, 0)).toEqual([{ node: "B", side: "right", at: 126 }]);
  });

  it("given the view scrolled so the far end is in it and the near one out, then the marker moves to the near end's side", () => {
    expect(offscreenEnds(nodes, [{ a: "A", b: "B" }], { ...view, x: 2000 }, 0)).toEqual([{ node: "A", side: "left", at: 126 }]);
  });

  it("given both ends in view, or both out, then no marker", () => {
    expect(offscreenEnds(nodes, [{ a: "A", b: "D" }], view, 0)).toEqual([]);
    expect(offscreenEnds(nodes, [{ a: "B", b: "C" }], view, 0)).toEqual([]);
  });

  it("given an end below the view, then the marker sits on the bottom border at its x, kept inside the border's ends", () => {
    expect(offscreenEnds(nodes, [{ a: "A", b: "C" }], view, 0)).toEqual([{ node: "C", side: "bottom", at: 200 }]);
    expect(offscreenEnds([node("A", 100, 100), node("E", -400, 2000)], [{ a: "A", b: "E" }], view, 0)).toEqual([{ node: "E", side: "bottom", at: 16 }]);
  });

  it("given an end with no box (folded into a pile or a collapsed group), then no marker: only scrolling hides a drawn end", () => {
    expect(offscreenEnds(nodes, [{ a: "A", b: "folded" }], view, 0)).toEqual([]);
  });

  it("given two lines to one hidden end, then one marker; the diagram's left offset shifts every box", () => {
    expect(
      offscreenEnds(
        nodes,
        [
          { a: "A", b: "B" },
          { a: "D", b: "B" },
        ],
        view,
        0,
      ),
    ).toHaveLength(1);
    expect(offscreenEnds(nodes, [{ a: "A", b: "D" }], view, 650)).toEqual([{ node: "D", side: "right", at: 326 }]);
  });

  it("given hidden ends whose markers would overlap on one border, then one marker for them, naming its first end and counting the rest", () => {
    // given: B and F right of the view 30 px apart in height (closer than a marker), G far below them on the same border
    const more = [...nodes, node("F", 2500, 130), node("G", 2500, 400)];
    const lines = ["B", "F", "G"].map((b) => ({ a: "A", b }));
    expect(offscreenEnds(more, lines, view, 0)).toEqual([
      { node: "B", side: "right", at: 126, more: 1 },
      { node: "G", side: "right", at: 426 },
    ]);
  });

  it("given a canvas thinner than two marker insets (10 px high), then the marker sits in its middle, never past its far border", () => {
    // given: A in view across a 1000 x 10 view, B right of it
    const thin = { x: 0, y: 100, width: 1000, height: 10 };
    expect(offscreenEnds(nodes, [{ a: "A", b: "B" }], thin, 0)).toEqual([{ node: "B", side: "right", at: 5 }]);
  });

  it("given a canvas not measured yet (0 x 0), then no marker", () => {
    expect(offscreenEnds(nodes, [{ a: "A", b: "B" }], { x: 0, y: 0, width: 0, height: 0 }, 0)).toEqual([]);
  });
});

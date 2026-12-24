// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { createPlateMeasurer } from "./measure";

function stubCanvas(width: number) {
  const measureText = vi.fn((_text: string) => ({ width }));
  const set: string[] = [];
  const ctx = {
    get font() {
      return set.at(-1) ?? "";
    },
    set font(v: string) {
      set.push(v);
    },
    measureText,
  };
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(ctx as unknown as CanvasRenderingContext2D);
  return { ctx, measureText };
}

afterEach(() => {
  vi.restoreAllMocks();
  document.documentElement.removeAttribute("style");
  Reflect.deleteProperty(document, "fonts");
});

describe("createPlateMeasurer", () => {
  it("returns the whole plate: the text rounded up plus 12 of padding, 16 more with an icon", async () => {
    stubCanvas(37.2);
    const plate = await createPlateMeasurer();
    expect(plate("blocks", false)).toBe(50);
    expect(plate("blocks", true)).toBe(66);
  });

  it("measures in the small text token's font", async () => {
    const { ctx } = stubCanvas(10);
    document.documentElement.style.setProperty("--type-small", '400 11px/14px "Segoe UI", sans-serif');
    await createPlateMeasurer();
    expect(ctx.font).toBe('400 11px/14px "Segoe UI", sans-serif');
  });

  it("waits for document.fonts.ready before it hands out a measure", async () => {
    const { measureText } = stubCanvas(20);
    let release!: () => void;
    const ready = new Promise<void>((r) => (release = r));
    Object.defineProperty(document, "fonts", { configurable: true, value: { ready } });
    let made = false;
    const pending = createPlateMeasurer().then((m) => {
      made = true;
      return m;
    });
    await Promise.resolve();
    await Promise.resolve();
    expect(made).toBe(false);
    release();
    const plate = await pending;
    expect(measureText).not.toHaveBeenCalled();
    expect(plate("x", false)).toBe(32);
  });

  it("memoises per text and icon: the canvas measures a text once", async () => {
    const { measureText } = stubCanvas(37.2);
    const plate = await createPlateMeasurer();
    plate("blocks", false);
    plate("blocks", false);
    plate("blocks", true);
    plate("cites", false);
    expect(measureText.mock.calls.map((c) => c[0])).toEqual(["blocks", "cites"]);
  });

  it("refuses a page with no 2d canvas rather than guessing a width", async () => {
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(null);
    await expect(createPlateMeasurer()).rejects.toThrow(/canvas/i);
  });
});

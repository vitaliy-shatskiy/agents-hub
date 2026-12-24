/** `space-6` on each side of `.ah-edge-label`. */
const PADDING = 12;
/** 12 px of icon and `space-4` of gap. */
const ICON = 16;

/** The layout engine never measures text: canvas `measureText` in `--type-small` after `document.fonts.ready`,
 * memoised per text. */
export async function createPlateMeasurer(): Promise<(text: string, icon: boolean) => number> {
  if (document.fonts) await document.fonts.ready;
  const ctx = document.createElement("canvas").getContext("2d");
  if (!ctx) throw new Error("createPlateMeasurer: this page has no 2d canvas to measure text with");
  const font = getComputedStyle(document.documentElement).getPropertyValue("--type-small").trim();
  // Without the design tokens the canvas keeps its default font.
  if (font) ctx.font = font;
  const seen = new Map<string, number>();
  return (text, icon) => {
    let width = seen.get(text);
    if (width === undefined) {
      width = Math.ceil(ctx.measureText(text).width);
      seen.set(text, width);
    }
    return width + PADDING + (icon ? ICON : 0);
  };
}

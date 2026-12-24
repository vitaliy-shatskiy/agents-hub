// The scale that brings a whole diagram into its canvas: `fitScale`, and the least scale that still reads.

type Size = { width: number; height: number };

/** At this scale the 11 px text token still draws at about 9 px, the least that reads. */
export const fitScaleMin = 0.8;
/** 1 when the world fits or the canvas is not laid out yet; null below `min`. */
export function fitScale(world: Size, view: Size, min = fitScaleMin): number | null {
  if (view.width <= 0 || view.height <= 0 || world.width <= 0 || world.height <= 0) return 1;
  const s = Math.min(1, view.width / world.width, view.height / world.height);
  return s >= min ? s : null;
}

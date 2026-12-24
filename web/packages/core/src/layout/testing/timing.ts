/** 5 warm-up calls, then the median of 31, in ms. */
export function median(f: () => unknown): number {
  for (let k = 0; k < 5; k++) f();
  const times: number[] = [];
  for (let k = 0; k < 31; k++) {
    const t0 = performance.now();
    f();
    times.push(performance.now() - t0);
  }
  times.sort((a, b) => a - b);
  return times[15] as number;
}

export const report = (name: string, ms: number, budget: number | null) => console.log(`perf ${name}: median ${ms.toFixed(2)} ms (${budget === null ? "no budget, measured" : `budget ${budget} ms`})`);

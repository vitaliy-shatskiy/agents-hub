// How many Playwright workers a run uses: AH_PW_WORKERS when set, else what the machine's cores and free memory allow, never under 4.
// Exports defaultWorkers, playwrightWorkers, thisMachine and their constants.
import { availableParallelism, freemem } from "node:os";

const GiB = 1024 ** 3;

export const workerFloor = 4;
export const reserveBytes = 8 * GiB;
/** One worker's peak (hub, Chromium, Playwright process): about 0.75 GB, rounded up. */
export const workerBytes = 1 * GiB;

export type Machine = { cores: number; freeBytes: number; perWorkerBytes?: number };

/** Half the logical cores (each worker drives a browser and a hub), bounded by the free memory above the reserve; at least the floor. */
export function defaultWorkers({ cores, freeBytes, perWorkerBytes = workerBytes }: Machine): number {
  const byCores = Math.floor(cores / 2);
  const byMemory = Math.floor((freeBytes - reserveBytes) / perWorkerBytes);
  return Math.max(workerFloor, Math.min(byCores, byMemory));
}

/** AH_PW_WORKERS (a positive safe integer, capped at the logical cores) wins; empty or unset falls back to the machine's default. */
export function playwrightWorkers(env: Record<string, string | undefined>, machine: Machine): number {
  const set = env.AH_PW_WORKERS ?? "";
  if (set === "") return defaultWorkers(machine);
  const n = Number(set);
  if (!/^[1-9]\d*$/.test(set) || !Number.isSafeInteger(n)) throw new Error(`AH_PW_WORKERS=${set}: expected a positive integer`);
  return Math.min(n, Math.max(machine.cores, 1));
}

export const thisMachine = (): Machine => ({ cores: availableParallelism(), freeBytes: freemem() });

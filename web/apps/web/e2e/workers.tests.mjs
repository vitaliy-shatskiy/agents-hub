// Run with `node --test`; the name keeps it out of Playwright's testMatch.
import assert from "node:assert/strict";
import { test } from "node:test";
import { defaultWorkers, playwrightWorkers, workerBytes, workerFloor } from "./workers.ts";

const GiB = 1024 ** 3;

test("given 32 logical cores and 38 GiB free, when 1 GiB per worker, then the cores bound it: 16 workers", () => {
  assert.equal(defaultWorkers({ cores: 32, freeBytes: 38 * GiB, perWorkerBytes: 1 * GiB }), 16);
});

test("given 32 cores but 14 GiB free, when 1 GiB per worker, then memory bounds it: (14 - 8) / 1 = 6 workers", () => {
  assert.equal(defaultWorkers({ cores: 32, freeBytes: 14 * GiB, perWorkerBytes: 1 * GiB }), 6);
});

test("given little free memory or few cores, then never fewer than the floor of 4", () => {
  assert.equal(defaultWorkers({ cores: 32, freeBytes: 6 * GiB, perWorkerBytes: 1 * GiB }), workerFloor);
  assert.equal(defaultWorkers({ cores: 4, freeBytes: 64 * GiB, perWorkerBytes: 1 * GiB }), workerFloor);
  assert.equal(workerFloor, 4);
});

test("given the measured per-worker size, when no size is passed, then that size divides the free memory", () => {
  assert.equal(defaultWorkers({ cores: 64, freeBytes: 8 * GiB + 10 * workerBytes }), 10);
});

test("given AH_PW_WORKERS, then it wins over the machine; a value that is not a positive integer throws", () => {
  const machine = { cores: 32, freeBytes: 38 * GiB };
  assert.equal(playwrightWorkers({ AH_PW_WORKERS: "2" }, machine), 2);
  assert.equal(playwrightWorkers({ AH_PW_WORKERS: "24" }, machine), 24);
  assert.equal(playwrightWorkers({}, machine), defaultWorkers(machine));
  assert.equal(playwrightWorkers({ AH_PW_WORKERS: "" }, machine), defaultWorkers(machine));
  for (const bad of ["0", "-3", "1.5", "four", "8x", "9".repeat(400), "9007199254740993"]) assert.throws(() => playwrightWorkers({ AH_PW_WORKERS: bad }, machine), /AH_PW_WORKERS/);
});

test("given AH_PW_WORKERS above the core count, then it is capped at the cores", () => {
  assert.equal(playwrightWorkers({ AH_PW_WORKERS: "999" }, { cores: 32, freeBytes: 38 * GiB }), 32);
});

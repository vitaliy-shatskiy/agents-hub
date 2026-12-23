// Run with `node --test`; the name keeps it out of Playwright's testMatch.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { test } from "node:test";
import { stopHub } from "./hub.ts";
import { startSwapped } from "./hub-swap.ts";

const old = { root: "old", slot: 0, port: 1, args: [], pid: 11, seedArgs: [] };
const next = { ...old, root: "next", pid: 0 };
const timedOut = () => new Error("the test hub did not answer /healthz within 60 s");

/** A process standing in for a hub whose start timed out: alive until something kills it. */
function strayHub() {
  return spawn(process.execPath, ["-e", "setInterval(() => {}, 1 << 30)"], { windowsHide: true, stdio: "ignore" });
}

test("given a start that times out with its hub process running, then that process is killed and the start's error surfaces", { timeout: 10_000 }, async () => {
  const stray = strayHub();
  const exited = once(stray, "exit");
  let current = next;
  const restored = [];
  try {
    const first = timedOut();
    const ports = {
      start: (s) => {
        current = { ...s, pid: stray.pid };
        return Promise.reject(first);
      },
      stop: stopHub,
      current: () => current,
      restore: (s) => {
        restored.push(s);
        return Promise.resolve();
      },
    };

    await assert.rejects(startSwapped(next, old, ports), (e) => e === first);

    await exited;
    assert.notEqual(stray.exitCode ?? stray.signalCode, null);
    assert.deepEqual(restored, [old]);
  } finally {
    if (stray.exitCode === null && stray.signalCode === null) stray.kill();
  }
});

test("given the restore fails too, then the start's error is thrown with the restore's error as its cause", async () => {
  const first = timedOut();
  const second = new Error("port 1 answers /healthz, but from pid 7, not the test hub's 12");
  const stopped = [];
  const ports = {
    start: () => Promise.reject(first),
    stop: (s) => stopped.push(s.pid),
    current: () => ({ ...next, pid: 42 }),
    restore: () => Promise.reject(second),
  };

  await assert.rejects(startSwapped(next, old, ports), (e) => e === first && e.cause === second);
  assert.deepEqual(stopped, [42]);
});

test("given a start that answers, then nothing is stopped or restored", async () => {
  const calls = [];
  const ports = {
    start: () => Promise.resolve(),
    stop: () => calls.push("stop"),
    current: () => next,
    restore: () => {
      calls.push("restore");
      return Promise.resolve();
    },
  };

  await startSwapped(next, old, ports);
  assert.deepEqual(calls, []);
});

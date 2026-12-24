// Starts a swapped-in hub and recovers when the start fails: exports startSwapped and SwapPorts.
import type { HubState } from "./hub";

/** What startSwapped does to hubs: hub.ts in the smoke, fakes in hub-swap.tests.mjs. */
export interface SwapPorts {
  /** Starts the hub of `s` and waits for it to answer; a start that fails may leave its process running. */
  start: (s: HubState) => Promise<unknown>;
  stop: (s: HubState) => void;
  /** The state as the last start wrote it (its pid included). */
  current: () => HubState;
  restore: (old: HubState) => Promise<unknown>;
}

/**
 * When starting `next` fails, its process is killed (it may hold the port) and `old` is restored before the error is
 * thrown; a failed recovery is the error's `cause`.
 */
export async function startSwapped(next: HubState, old: HubState, ports: SwapPorts): Promise<void> {
  try {
    await ports.start(next);
  } catch (first) {
    try {
      ports.stop(ports.current());
      await ports.restore(old);
    } catch (second) {
      throw withCause(first, second);
    }
    throw first;
  }
}

/** `first` carrying `second` as its cause; a value that is no Error, or one with a cause of its own, is wrapped instead. */
function withCause(first: unknown, second: unknown): Error {
  if (first instanceof Error && first.cause === undefined) {
    first.cause = second;
    return first;
  }
  return new Error(first instanceof Error ? first.message : String(first), { cause: second });
}

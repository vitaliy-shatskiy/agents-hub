/** React's async `act`, for tests whose `fn` has nothing of its own to await. */
import { act } from "@testing-library/react";

// The async callback is the point: act then awaits the microtasks and effects `fn` starts, which a sync callback does
// not.
export const actAsync = <T>(fn: () => T | Promise<T>): Promise<T> => act(async () => fn());

// @vitest-environment jsdom
import { act, renderHook } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { guessViewport, useViewport } from "./useViewport";

describe("useViewport (D26: the consuming end of onViewport)", () => {
  it("starts from the guess; a reported size becomes the viewport; the same size again keeps the object", () => {
    const { result } = renderHook(() => useViewport());
    expect(result.current[0]).toEqual(guessViewport());
    act(() => result.current[1]({ width: 811, height: 507 }));
    expect(result.current[0]).toEqual({ width: 811, height: 507 });
    const was = result.current[0];
    act(() => result.current[1]({ width: 811, height: 507 }));
    expect(result.current[0]).toBe(was);
    act(() => result.current[1]({ width: 640, height: 507 }));
    expect(result.current[0]).toEqual({ width: 640, height: 507 });
  });
});

// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlySession, setReadOnly } from "../shell/readOnly";
import { toasts } from "../shell/toasts";
import { BulkBar } from "./BulkBar";
import { fakeHub } from "./fakeHub";

beforeEach(() => {
  readOnlySession.set(null);
  toasts.set([]);
});
afterEach(cleanup);

describe("BulkBar in a read-only agent session", () => {
  it("the locked Status and Priority buttons keep their chevron: the locked look changes the colour, never the shape", () => {
    setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 10, 12));
    const hub = fakeHub({});
    const props = { tasks: [{ id: "T1", code: "DEMO-1", revision: 1, status: "open", blocked: false }], limit: 100, overCap: false, onKeep: vi.fn(), refresh: vi.fn(), onDuplicate: vi.fn() };
    render(<BulkBar {...(props as unknown as Parameters<typeof BulkBar>[0])} />, { wrapper: hub.wrapper });
    for (const name of ["Set status", "Set priority"]) {
      const b = screen.getByRole("button", { name: new RegExp(`^${name}`) });
      expect(b.className).toBe("ah-btn ah-btn--sm ah-btn--locked");
      expect(b.getAttribute("aria-disabled")).toBe("true");
      expect(b.querySelector(".ah-btn__label + svg")).not.toBeNull();
      fireEvent.click(b);
    }
    expect(screen.queryByRole("menu")).toBeNull();
    expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
  });
});

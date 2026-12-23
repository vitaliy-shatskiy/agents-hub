import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { closeToast, toast, toastMs, toasts } from "./toasts";

beforeEach(() => {
  vi.useFakeTimers();
  toasts.set([]);
});
afterEach(() => vi.useRealTimers());

const say = (title: string, tone: "success" | "info" | "error" = "info") => toast({ tone, title, text: `${title} text` });
const titles = () => toasts.get().map((x) => x.title);

describe("toasts", () => {
  it("a fourth drops the oldest", () => {
    ["a", "b", "c", "d"].forEach((x) => say(x));
    expect(titles()).toEqual(["b", "c", "d"]);
  });

  it("success leaves after 8 s", () => {
    say("saved", "success");
    vi.advanceTimersByTime(toastMs - 1);
    expect(titles()).toEqual(["saved"]);
    vi.advanceTimersByTime(1);
    expect(titles()).toEqual([]);
  });

  it("an error stays until it is closed", () => {
    say("failed", "error");
    vi.advanceTimersByTime(toastMs * 10);
    expect(titles()).toEqual(["failed"]);
    closeToast(toasts.get()[0]!.id);
    expect(titles()).toEqual([]);
  });

  it("closing one leaves the others; a timer of a toast already gone changes nothing", () => {
    say("a", "success");
    say("b", "error");
    closeToast(toasts.get()[0]!.id);
    expect(titles()).toEqual(["b"]);
    const before = toasts.get();
    vi.advanceTimersByTime(toastMs);
    expect(toasts.get()).toBe(before);
  });

  it("ids never repeat", () => {
    say("a");
    say("b");
    const [a, b] = toasts.get();
    expect(a!.id).not.toBe(b!.id);
  });
});

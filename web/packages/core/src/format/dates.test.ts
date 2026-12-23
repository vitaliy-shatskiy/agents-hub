import { describe, expect, it } from "vitest";
import { formatClock, formatDate, formatDateTime, formatLeft, formatRelative, formatTime } from "./dates";

describe("dates", () => {
  it("day first, 24-hour, seconds on request", () => {
    expect(formatDateTime(new Date(2026, 9, 3, 14, 20, 5), true)).toBe("03.10.2026 14:20:05");
    expect(formatDateTime(new Date(2026, 9, 3, 14, 20, 5))).toBe("03.10.2026 14:20");
  });
  it("midnight is 00:00", () => expect(formatDateTime(new Date(2026, 0, 1, 0, 0))).toBe("01.01.2026 00:00"));
  it("date only", () => expect(formatDate(new Date(2026, 11, 31))).toBe("31.12.2026"));
});

describe("formatRelative", () => {
  const now = new Date(2026, 9, 3, 14, 20, 0);
  const ago = (ms: number) => new Date(now.getTime() - ms);
  it("under a minute, and the future, is now", () => {
    expect(formatRelative(ago(59_000), now)).toBe("just now");
    expect(formatRelative(ago(-5_000), now)).toBe("just now");
  });
  it("minutes, then hours", () => {
    expect(formatRelative(ago(60_000), now)).toBe("1 min ago");
    expect(formatRelative(ago(59 * 60_000), now)).toBe("59 min ago");
    expect(formatRelative(ago(60 * 60_000), now)).toBe("1 h ago");
    expect(formatRelative(ago(23 * 3_600_000 + 59 * 60_000), now)).toBe("23 h ago");
  });
  it("a day or more is the date and time", () => expect(formatRelative(ago(24 * 3_600_000), now)).toBe("02.10.2026 14:20"));
});

describe("time and time left", () => {
  it("HH:mm, 24-hour", () => expect(formatTime(new Date(2026, 9, 3, 0, 5))).toBe("00:05"));
  it("whole minutes left, rounded up, hours from 60", () => {
    expect(formatLeft(13 * 3_600_000 + 47 * 60_000 + 1_000)).toBe("13 h 48 min");
    expect(formatLeft(59 * 60_000)).toBe("59 min");
    expect(formatLeft(60 * 60_000)).toBe("1 h 0 min");
    expect(formatLeft(-1)).toBe("0 min");
  });
});
describe("formatClock", () => {
  it("mm:ss, rounded down, never negative", () => {
    expect(formatClock(8 * 60_000 + 41_999)).toBe("08:41");
    expect(formatClock(10 * 60_000)).toBe("10:00");
    expect(formatClock(-5)).toBe("00:00");
  });
});

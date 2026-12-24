// @vitest-environment jsdom
import { readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { IEnvironment } from "relay-runtime";
import { commitWrite, ReadOnlyError, readOnlySession, refuseWriteKey, setReadOnly } from "./readOnly";
import { toasts } from "./toasts";

const src = join(import.meta.dirname, "..");
const files = (dir: string): string[] =>
  readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = join(dir, e.name);
    if (e.isDirectory()) return e.name === "__generated__" || e.name === "design" ? [] : files(p);
    return /\.tsx?$/.test(e.name) && !/\.test\.tsx?$/.test(e.name) ? [p] : [];
  });

beforeEach(() => {
  readOnlySession.set(null);
  toasts.set([]);
});

describe("the read-only agent session", () => {
  it("no source sends a mutation past the lock: commitMutation and useMutation live in shell/readOnly.ts only", () => {
    const all = files(src);
    expect(all.length).toBeGreaterThan(100);
    const direct = all.filter((f) => /\b(commitMutation|useMutation)\b/.test(readFileSync(f, "utf8"))).map((f) => relative(src, f).replaceAll("\\", "/"));
    expect(direct).toEqual(["shell/readOnly.ts"]);
    // Positive control: the writers go through the lock.
    expect(all.filter((f) => /\bcommitWrite\b/.test(readFileSync(f, "utf8"))).length).toBeGreaterThan(5);
  });

  it("a write in a read-only session is not sent: the caller gets ReadOnlyError and one info toast says so", () => {
    setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 10, 12));
    expect(readOnlySession.get()).toEqual({ until: new Date(2026, 9, 6, 11, 12), ended: false });
    const onError = vi.fn();
    const env = {} as IEnvironment;
    commitWrite(env, { mutation: {} as never, variables: {}, onError });
    commitWrite(env, { mutation: {} as never, variables: {}, onError });
    expect(onError).toHaveBeenCalledTimes(2);
    expect(onError.mock.calls[0]![0]).toBeInstanceOf(ReadOnlyError);
    expect(toasts.get().map((x) => [x.tone, x.title, x.text])).toEqual([["info", "Read-only session.", "Nothing was changed: an agent can look, not change."]]);
  });

  it("the session ends at its time; the owner's session is no session", () => {
    setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 11, 12));
    expect(readOnlySession.get()?.ended).toBe(true);
    setReadOnly(null, new Date());
    expect(readOnlySession.get()).toBeNull();
  });

  it("a screen's write key in a read-only session is used up and says why once; the owner's key passes", () => {
    const key = () => new KeyboardEvent("keydown", { key: "l", cancelable: true });
    const owners = key();
    expect(refuseWriteKey(owners)).toBe(false);
    expect(owners.defaultPrevented).toBe(false);
    expect(toasts.get()).toEqual([]);
    setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 10, 12));
    const first = key();
    const second = key();
    expect(refuseWriteKey(first)).toBe(true);
    expect(refuseWriteKey(second)).toBe(true);
    expect([first.defaultPrevented, second.defaultPrevented]).toEqual([true, true]);
    expect(toasts.get().map((x) => x.title)).toEqual(["Read-only session."]);
  });
});

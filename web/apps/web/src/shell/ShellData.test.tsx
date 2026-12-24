// @vitest-environment jsdom
import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { HttpError, HubUnreachable } from "@agentshub/core/relay/environment";
import { reachable, session, signInStamp, unauthorized } from "../state";
import { fakeHub, type HubHandlers } from "../tasks/fakeHub";
import { feedCheck, useShellData } from "./ShellData";

const statusAnswer = {
  data: {
    hubStatus: { version: "1.0", backup: { lastVerifiedAt: null, ok: true, error: null }, queue: { waiting: 0, rejected: 0 }, workers: [], eco: null },
  },
};
const shellAnswer = {
  data: {
    viewer: { name: "owner", readOnlyUntil: null, agent: null, agentSession: null, linkMadeAt: null, linkMadeBy: null },
    ...statusAnswer.data,
    agentUsageEnabled: true,
    projects: { edges: [], pageInfo: { hasNextPage: false } },
  },
};
const signIn = { onUnauthorized: unauthorized, stamp: signInStamp };

async function shellAfterDrop(status: HubHandlers["x"]) {
  const hub = fakeHub({ ShellDataQuery: () => shellAnswer, ShellDataStatusQuery: status }, signIn);
  const view = renderHook(() => useShellData(), { wrapper: hub.wrapper });
  await waitFor(() => expect(view.result.current.shell).not.toBeNull());
  act(() => reachable.set(false));
  return view.result;
}

afterEach(() => {
  reachable.set(true);
  session.set("unknown");
});

describe("useShellData after a socket drop", () => {
  it("a 401 is the hub answering: the unreachable banner goes and the session has expired", async () => {
    const result = await shellAfterDrop(() => new Response("", { status: 401 }));

    const answered = await act(() => result.current.refresh());

    expect(answered).toBe(false);
    expect(reachable.get()).toBe(true);
    expect(session.get()).toBe("expired");
  });

  it("a 500 without a JSON body is the hub answering too, and the session holds", async () => {
    const result = await shellAfterDrop(() => new Response("boom", { status: 500 }));

    await act(() => result.current.refresh());

    expect(reachable.get()).toBe(true);
    expect(session.get()).toBe("signedIn");
  });

  it("a request the hub never answered keeps the unreachable banner", async () => {
    const result = await shellAfterDrop(() => {
      throw new TypeError("Failed to fetch");
    });

    await act(() => result.current.refresh());

    expect(reachable.get()).toBe(false);
  });

  it("a boot answered with a 401 clears the unreachable banner", async () => {
    const hub = fakeHub({ ShellDataQuery: () => new Response("", { status: 401 }) }, signIn);
    reachable.set(false);

    renderHook(() => useShellData(), { wrapper: hub.wrapper });

    await waitFor(() => expect(reachable.get()).toBe(true));
    expect(session.get()).toBe("signedOut");
  });
});

describe("feedCheck: what the change feed makes of its status check", () => {
  it.each([
    ["an answer", null, true, "ok"],
    ["a 401: the session ended", new HttpError(401), true, "ended"],
    ["a 403: the session ended", new HttpError(403), true, "ended"],
    ["a 503 after a socket drop: the hub is back but failing, retry", new HttpError(503), true, "lost"],
    ["a 500 without JSON: retry", new HttpError(500), true, "lost"],
    ["no answer at all", new HubUnreachable(new TypeError("Failed to fetch")), false, "lost"],
  ] as const)("%s", (_name, failure, up, expected) => {
    expect(feedCheck(failure, up)).toBe(expected);
  });
});

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { RequestParameters } from "relay-runtime";
import { createEnvironment } from "@agentshub/core/relay/environment";
import { newSession, saves, session, signInStamp, unauthorized } from "./state";

const query = { id: "q1", text: "query Q { viewer { name } }", name: "Q", operationKind: "query", cacheID: "q1", metadata: {} } as unknown as RequestParameters;

function hub() {
  const answers: ((status: number) => void)[] = [];
  const env = createEnvironment({
    fetch: () => new Promise<Response>((resolve) => answers.push((status) => resolve(new Response("{}", { status, headers: { "Content-Type": "application/json" } })))),
    wsUrl: "ws://x",
    persisted: true,
    onUnauthorized: unauthorized,
    stamp: signInStamp,
  });
  return () => {
    const done = new Promise<void>((resolve) =>
      env
        .getNetwork()
        .execute(query, {}, {})
        .subscribe({ next: () => resolve(), error: () => resolve() }),
    );
    const answer = answers.at(-1)!;
    return async (status: number) => {
      answer(status);
      await done;
    };
  };
}

describe("a 401 and the sign-in it may predate (D121)", () => {
  beforeEach(() => {
    saves.clear();
    session.set("signedIn");
  });

  it("after the banner's sign-in, a 401 to a request sent before it raises no banner; one sent after it does", async () => {
    const send = hub();
    const old = send();
    await send()(401);
    expect(session.get()).toBe("expired");
    newSession("signedIn");
    await saves.resume();
    await old(401);
    expect(session.get()).toBe("signedIn");
    expect(await saves.save({ label: "a", send: async () => {} })).toBe("sent");
    await send()(401);
    expect(session.get()).toBe("expired");
    expect(await saves.save({ label: "b", send: async () => {} })).toBe("waiting");
  });

  it("after a sign-in at /signin, a 401 to a request sent before it does not send the page back; one sent after it does", async () => {
    const send = hub();
    const old = send();
    newSession("unknown");
    await old(401);
    expect(session.get()).toBe("unknown");
    await send()(401);
    expect(session.get()).toBe("signedOut");
  });

  it("a SESSION_ENDED raises no banner by itself (the socket's ticket may have run out under a slid cookie): the HTTP check's 401 does", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const answers = [200, 401];
    const env = createEnvironment({
      fetch: () => Promise.resolve(new Response("{}", { status: answers.shift()!, headers: { "Content-Type": "application/json" } })),
      wsUrl: "ws://x/graphql",
      persisted: false,
      onUnauthorized: unauthorized,
      stamp: signInStamp,
    });
    const check = () =>
      new Promise<void>((resolve) =>
        env
          .getNetwork()
          .execute(query, {}, {})
          .subscribe({ next: () => resolve(), error: () => resolve() }),
      );
    const ended: unknown[] = [];
    env
      .getNetwork()
      .execute(changes, { afterSeq: 0 }, {})
      .subscribe({ error: (e: unknown) => ended.push(e) });
    await until(() => FakeSocket.subscribes.length === 1);
    FakeSocket.all[0]!.push({ id: FakeSocket.subscribes[0], type: "error", payload: [{ message: "ended", extensions: { code: "SESSION_ENDED" } }] });
    await until(() => ended.length === 1);
    expect(session.get()).toBe("signedIn");
    await check();
    expect(session.get()).toBe("signedIn");
    expect(await saves.save({ label: "a", send: async () => {} })).toBe("sent");
    await check();
    expect(session.get()).toBe("expired");
  });
});

const changes = {
  id: "s1",
  text: "subscription S($afterSeq: Long!) { changes(afterSeq: $afterSeq) { seq } }",
  name: "S",
  operationKind: "subscription",
  cacheID: "s1",
  metadata: {},
} as unknown as RequestParameters;

afterEach(() => {
  vi.unstubAllGlobals();
  FakeSocket.all = [];
  FakeSocket.subscribes = [];
});

class FakeSocket {
  static OPEN = 1;
  static all: FakeSocket[] = [];
  static subscribes: string[] = [];
  readyState = 0;
  protocol = "graphql-transport-ws";
  onopen: (() => void) | null = null;
  onmessage: ((e: { data: string }) => void) | null = null;
  onclose: ((e: { code: number; reason: string; wasClean: boolean }) => void) | null = null;
  onerror: ((e: unknown) => void) | null = null;
  constructor(readonly url: string) {
    FakeSocket.all.push(this);
    queueMicrotask(() => {
      this.readyState = 1;
      this.onopen?.();
    });
  }
  send(raw: string) {
    const msg = JSON.parse(raw) as { type: string; id: string };
    if (msg.type === "connection_init") this.push({ type: "connection_ack" });
    if (msg.type === "subscribe") FakeSocket.subscribes.push(msg.id);
  }
  push(msg: unknown) {
    queueMicrotask(() => this.onmessage?.({ data: JSON.stringify(msg) }));
  }
  close(code = 1000) {
    this.drop(code);
  }
  drop(code: number) {
    this.readyState = 3;
    this.onclose?.({ code, reason: "", wasClean: code === 1000 });
  }
}

const until = (cond: () => boolean, ms = 30_000) =>
  vi.waitFor(
    () => {
      if (!cond()) throw new Error("timed out");
    },
    { timeout: ms, interval: 10 },
  );

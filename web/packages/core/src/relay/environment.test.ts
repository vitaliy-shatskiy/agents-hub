import { afterEach, describe, expect, it, vi } from "vitest";
import type { RequestParameters } from "relay-runtime";
import { createEnvironment, HttpError, HubUnreachable, maxReadAgain, readAgainWaitMs } from "./environment";

const query = {
  id: "q1",
  text: "query ViewerQuery { viewer { name } }",
  name: "ViewerQuery",
  operationKind: "query",
  cacheID: "q1",
  metadata: {},
} as unknown as RequestParameters;

const changes = {
  id: "s1",
  text: "subscription ChangesSubscription($afterSeq: Long!) { changes(afterSeq: $afterSeq) { seq } }",
  name: "ChangesSubscription",
  operationKind: "subscription",
  cacheID: "s1",
  metadata: {},
} as unknown as RequestParameters;

function fakeFetch(status = 200, body: unknown = { data: { viewer: { name: "owner" } } }, type = "application/json") {
  return vi.fn((_url: string | URL | Request, _init?: RequestInit) => Promise.resolve(new Response(typeof body === "string" ? body : JSON.stringify(body), { status, headers: { "Content-Type": type } })));
}

function run(env: ReturnType<typeof createEnvironment>, params: RequestParameters, variables = {}) {
  return new Promise<unknown>((resolve, reject) => env.getNetwork().execute(params, variables, {}).subscribe({ next: resolve, error: reject }));
}

describe("createEnvironment fetch", () => {
  it("production posts the persisted id with the site header and same-origin credentials", async () => {
    const fetch = fakeFetch();
    const env = createEnvironment({ fetch, wsUrl: "ws://localhost/graphql", persisted: true });
    expect(await run(env, query, { a: 1 })).toEqual({ data: { viewer: { name: "owner" } } });
    const [url, init] = fetch.mock.calls[0]!;
    expect(url).toBe("/graphql");
    expect(init?.method).toBe("POST");
    expect(init?.credentials).toBe("same-origin");
    expect(new Headers(init?.headers).get("X-AgentsHub-Site")).toBe("1");
    expect(JSON.parse(init?.body as string)).toEqual({ id: "q1", variables: { a: 1 } });
  });

  it("an answer refused with READ_ONLY calls onReadOnly (HTTP 400 with the errors); any other answer does not", async () => {
    const onReadOnly = vi.fn();
    const refused = { errors: [{ message: "Read-only agent session", extensions: { code: "READ_ONLY" } }] };
    const env = createEnvironment({ fetch: fakeFetch(400, refused), wsUrl: "ws://x", persisted: true, onReadOnly });
    expect(await run(env, query)).toEqual(refused);
    expect(onReadOnly).toHaveBeenCalledTimes(1);
    const other = createEnvironment({ fetch: fakeFetch(200, { errors: [{ message: "no", extensions: { code: "REFUSED" } }] }), wsUrl: "ws://x", persisted: true, onReadOnly });
    await run(other, query);
    await run(createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://x", persisted: true, onReadOnly }), query);
    expect(onReadOnly).toHaveBeenCalledTimes(1);
  });

  // a slow read sent before a write answered after it and restored the old value
  describe("a read a write's answer overtook", () => {
    const mutation = { ...query, id: "m1", text: "mutation MarkMutation { mark { id } }", name: "MarkMutation", operationKind: "mutation", cacheID: "m1" } as unknown as RequestParameters;
    const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { "Content-Type": "application/json" } });
    function hub() {
      let state = "old";
      let release: () => void = () => undefined;
      const held = new Promise<void>((r) => (release = r));
      const sent: string[] = [];
      const fetch = vi.fn(async (_u: string | URL | Request, init?: RequestInit) => {
        const name = (JSON.parse(init?.body as string) as { id: string }).id;
        sent.push(name);
        if (name === "m1") {
          state = "new";
          return json({ data: { mark: { id: "F1" } } });
        }
        const seen = state; // read as the request reaches the hub, answered when the test releases the first one
        if (sent.filter((x) => x === "q1").length === 1) await held;
        return json({ data: { viewer: { name: seen } } });
      });
      return { fetch, sent, release: () => release() };
    }

    it("is sent again, and only the answer after the write reaches the caller", async () => {
      const h = hub();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      const slow = run(env, query);
      await run(env, mutation);
      h.release();
      expect(await slow).toEqual({ data: { viewer: { name: "new" } } });
      expect(h.sent).toEqual(["q1", "m1", "q1"]);
    });

    it("a read no write overtook goes once", async () => {
      const h = hub();
      h.release();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      expect(await run(env, query)).toEqual({ data: { viewer: { name: "old" } } });
      await run(env, mutation);
      expect(await run(env, query)).toEqual({ data: { viewer: { name: "new" } } });
      expect(h.sent).toEqual(["q1", "m1", "q1"]);
    });

    /** A hub the test drives: a write is held until commit(), which moves the state on (1, 2, ...) and answers it; a read sees
     * the state on arrival and is held until answer() (oldest first). The first read always goes to the hub; `again` answers
     * every later one instead, when given. */
    function heldHub(opts: { write?: () => Response; again?: () => Promise<Response> } = {}) {
      let state = 0;
      const writes: (() => void)[] = [];
      const reads: (() => void)[] = [];
      const sent: string[] = [];
      const signals: (AbortSignal | null | undefined)[] = [];
      const fetch = vi.fn(async (_u: string | URL | Request, init?: RequestInit) => {
        const name = (JSON.parse(init?.body as string) as { id: string }).id;
        sent.push(name);
        signals.push(init?.signal);
        if (name === "m1") {
          if (opts.write) return opts.write();
          await new Promise<void>((r) => writes.push(r));
          state++;
          return json({ data: { mark: { name: String(state) } } });
        }
        if (opts.again && sent.filter((x) => x === "q1").length > 1) return opts.again();
        const seen = state;
        await new Promise<void>((r) => reads.push(r));
        return json({ data: { viewer: { name: String(seen) } } });
      });
      return { fetch, sent, signals, writes, reads, state: () => String(state), commit: () => writes.shift()?.(), answer: () => reads.shift()?.() };
    }
    /** What the store ends with: the value of the answer delivered last, a read's or a write's. */
    function store(env: ReturnType<typeof createEnvironment>) {
      const s = { value: "", run: (p: RequestParameters) => run(env, p).then((r) => ((s.value = nameOf(r)), r)) };
      return s;
    }
    const nameOf = (r: unknown) => {
      const data = (r as { data?: { viewer?: { name?: string }; mark?: { name?: string } } }).data;
      return data?.viewer?.name ?? data?.mark?.name ?? "";
    };
    const reads = (sent: string[]) => sent.filter((x) => x === "q1").length;
    const tick = () => pastWindow(20);
    /** Answers the reads still out until `p` settles. */
    async function drain(h: ReturnType<typeof heldHub>, p: Promise<unknown>) {
      let done = false;
      void p.finally(() => (done = true));
      while (!done) {
        await until(() => done || h.reads.length > 0);
        h.answer();
        await tick();
      }
    }

    it("a re-send waits for the writes still out, so the store ends with the hub's last state", async () => {
      // given a read out, a write answered and a second write still out as the read answers
      const h = heldHub();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      const s = store(env);
      const slow = s.run(query);
      await until(() => h.reads.length === 1);
      const m1 = s.run(mutation);
      await until(() => h.writes.length === 1);
      h.commit();
      await m1;
      const m2 = s.run(mutation);
      await until(() => h.writes.length === 1);
      h.answer();
      await tick();
      h.commit();
      await m2;
      // and a third write out as the re-send answers
      await until(() => h.reads.length === 1);
      const m3 = s.run(mutation);
      await until(() => h.writes.length === 1);
      h.answer();
      await tick();
      h.commit();
      await m3;
      await drain(h, slow);
      // then what the screen holds is what the hub holds
      expect(h.state()).toBe("3");
      expect(s.value).toBe("3");
      expect(reads(h.sent)).toBe(2);
    });

    it("a burst of writes, some still out as the read answers, costs one re-send", async () => {
      const h = heldHub();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      const slow = run(env, query);
      await until(() => h.reads.length === 1);
      const burst = [1, 2, 3, 4, 5].map(() => run(env, mutation));
      await until(() => h.writes.length === 5);
      for (let i = 0; i < 3; i++) h.commit();
      await tick();
      h.answer();
      await tick();
      expect(reads(h.sent)).toBe(1); // nothing goes while writes are out
      h.commit();
      h.commit();
      await Promise.all(burst);
      await drain(h, slow);
      expect(nameOf(await slow)).toBe("5");
      expect(reads(h.sent)).toBe(2);
    });

    it("the wait for writes still out is bounded: a write that never answers holds a re-send readAgainWaitMs at most", async () => {
      vi.useFakeTimers();
      try {
        const h = heldHub();
        const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
        const slow = run(env, query);
        await vi.advanceTimersByTimeAsync(0);
        const m1 = run(env, mutation);
        await vi.advanceTimersByTimeAsync(0);
        h.commit();
        await m1;
        void run(env, mutation); // never answers
        await vi.advanceTimersByTimeAsync(0);
        h.answer();
        await vi.advanceTimersByTimeAsync(readAgainWaitMs - 1);
        expect(reads(h.sent)).toBe(1);
        await vi.advanceTimersByTimeAsync(1);
        expect(reads(h.sent)).toBe(2);
        h.answer();
        expect(nameOf(await slow)).toBe("1");
      } finally {
        vi.useRealTimers();
      }
    });

    it("writes landing during every re-send stop it at maxReadAgain: no storm", async () => {
      const h = heldHub();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      const slow = run(env, query);
      for (let i = 0; i <= maxReadAgain; i++) {
        await until(() => h.reads.length === 1);
        const m = run(env, mutation);
        await until(() => h.writes.length === 1);
        h.commit();
        await m;
        h.answer();
        await tick();
      }
      await slow;
      expect(reads(h.sent)).toBe(1 + maxReadAgain);
      expect(h.reads).toHaveLength(0);
    });

    it("two overlapping reads of one query: the overtaken one, sent again, does not put the older value back", async () => {
      const h = heldHub();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      const s = store(env);
      const first = s.run(query);
      await until(() => h.reads.length === 1);
      const m1 = s.run(mutation);
      await until(() => h.writes.length === 1);
      h.commit();
      await m1;
      const second = s.run(query);
      await until(() => h.reads.length === 2);
      h.reads.splice(1, 1)[0]?.(); // the second read, sent after the write, answers first
      expect(nameOf(await second)).toBe("1");
      await drain(h, first);
      expect(nameOf(await first)).toBe("1");
      expect(s.value).toBe("1");
    });

    it("a write that failed (HTTP 500, or GraphQL errors) sends no read again", async () => {
      const failures = [() => new Response("boom", { status: 500, headers: { "Content-Type": "text/plain" } }), () => json({ errors: [{ message: "no", extensions: { code: "REFUSED" } }] })];
      for (const write of failures) {
        const h = heldHub({ write });
        const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
        const slow = run(env, query);
        await until(() => h.reads.length === 1);
        await run(env, mutation).catch(() => undefined);
        h.answer();
        expect(nameOf(await slow)).toBe("0");
        expect(h.sent).toEqual(["q1", "m1"]);
      }
    });

    it("every request carries a signal; unsubscribing aborts it, and nothing is sent again after", async () => {
      // unsubscribed while the read is out
      const h = heldHub();
      const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
      const sub = env.getNetwork().execute(query, {}, {}).subscribe({});
      await until(() => h.reads.length === 1);
      const m1 = run(env, mutation);
      await until(() => h.writes.length === 1);
      h.commit();
      await m1;
      expect(h.signals[1]).toBeInstanceOf(AbortSignal);
      sub.unsubscribe();
      expect(h.signals[0]?.aborted).toBe(true);
      h.answer();
      await tick();
      expect(h.sent).toEqual(["q1", "m1"]);
      // unsubscribed while the re-send waits for a write still out
      const g = heldHub();
      const env2 = createEnvironment({ fetch: g.fetch, wsUrl: "ws://x", persisted: true });
      const sub2 = env2.getNetwork().execute(query, {}, {}).subscribe({});
      await until(() => g.reads.length === 1);
      const n1 = run(env2, mutation);
      await until(() => g.writes.length === 1);
      g.commit();
      await n1;
      const n2 = run(env2, mutation);
      await until(() => g.writes.length === 1);
      g.answer();
      await tick();
      sub2.unsubscribe();
      g.commit();
      await n2;
      await tick();
      expect(g.sent).toEqual(["q1", "m1", "m1"]);
    });

    it("a re-send that fails keeps the answer the read had; a 401 or 403 on it still surfaces", async () => {
      const overtaken = async (again: () => Promise<Response>) => {
        const h = heldHub({ again });
        const env = createEnvironment({ fetch: h.fetch, wsUrl: "ws://x", persisted: true });
        const slow = run(env, query);
        await until(() => h.reads.length === 1);
        const m1 = run(env, mutation);
        await until(() => h.writes.length === 1);
        h.commit();
        await m1;
        h.answer();
        return slow.catch((e: unknown) => e);
      };
      expect(await overtaken(() => Promise.reject(new TypeError("Failed to fetch")))).toEqual({ data: { viewer: { name: "0" } } });
      expect(await overtaken(() => Promise.resolve(new Response("bad gateway", { status: 502, headers: { "Content-Type": "text/plain" } })))).toEqual({ data: { viewer: { name: "0" } } });
      for (const status of [401, 403]) {
        const err = await overtaken(() => Promise.resolve(new Response("", { status })));
        expect(err).toBeInstanceOf(HttpError);
        expect((err as HttpError).status).toBe(status);
      }
    });
  });

  it("development posts the query text", async () => {
    const fetch = fakeFetch();
    const env = createEnvironment({ fetch, wsUrl: "ws://localhost/graphql", persisted: false });
    await run(env, query);
    const [, init] = fetch.mock.calls[0]!;
    expect(new Headers(init?.headers).get("X-AgentsHub-Site")).toBe("1");
    expect(JSON.parse(init?.body as string)).toEqual({ query: query.text, variables: {} });
  });

  it("a request the hub never answers is HubUnreachable, with the fetch's own error as its cause", async () => {
    const lost = new TypeError("Failed to fetch");
    const env = createEnvironment({ fetch: () => Promise.reject(lost), wsUrl: "ws://x", persisted: true });
    const err = await run(env, query).catch((e: unknown) => e);
    expect(err).toBeInstanceOf(HubUnreachable);
    expect((err as HubUnreachable).cause).toBe(lost);
    // an answer the hub gave is never one
    expect(await run(createEnvironment({ fetch: fakeFetch(502, "bad gateway", "text/plain"), wsUrl: "ws://x", persisted: true }), query).catch((e: unknown) => e)).toBeInstanceOf(HttpError);
  });

  it("an answer whose body the lost connection cut is HubUnreachable; a body that is not JSON is not", async () => {
    const cut = new TypeError("terminated");
    const body = new ReadableStream({ start: (c) => c.error(cut) });
    const env = createEnvironment({ fetch: () => Promise.resolve(new Response(body, { headers: { "Content-Type": "application/json" } })), wsUrl: "ws://x", persisted: true });
    const err = await run(env, query).catch((e: unknown) => e);
    expect(err).toBeInstanceOf(HubUnreachable);
    expect((err as HubUnreachable).cause).toBe(cut);
    const bad = await run(createEnvironment({ fetch: fakeFetch(200, "not json"), wsUrl: "ws://x", persisted: true }), query).catch((e: unknown) => e);
    expect(bad).toBeInstanceOf(SyntaxError);
  });

  it("only the fetch's own TypeError means no answer: another rejection stays as it is", async () => {
    const odd = new Error("a bug in a fetch wrapper");
    const err = await run(createEnvironment({ fetch: () => Promise.reject(odd), wsUrl: "ws://x", persisted: true }), query).catch((e: unknown) => e);
    expect(err).toBe(odd);
  });

  it("a refusal without a GraphQL body is an HttpError with its status", async () => {
    const env = createEnvironment({ fetch: fakeFetch(401, "", "text/plain"), wsUrl: "ws://x", persisted: true });
    const err = await run(env, query).catch((e: unknown) => e);
    expect(err).toBeInstanceOf(HttpError);
    expect((err as HttpError).status).toBe(401);
  });

  it("401 and 403 are HttpErrors whatever the body; only 401 calls onUnauthorized", async () => {
    const onUnauthorized = vi.fn();
    const problem = { title: "Unauthorized" };
    const env401 = createEnvironment({ fetch: fakeFetch(401, problem, "application/problem+json"), wsUrl: "ws://x", persisted: true, onUnauthorized });
    expect(((await run(env401, query).catch((e: unknown) => e)) as HttpError).status).toBe(401);
    expect(onUnauthorized).toHaveBeenCalledTimes(1);
    const env403 = createEnvironment({ fetch: fakeFetch(403, problem, "application/json"), wsUrl: "ws://x", persisted: true, onUnauthorized });
    const err = await run(env403, query).catch((e: unknown) => e);
    expect(err).toBeInstanceOf(HttpError);
    expect((err as HttpError).status).toBe(403);
    expect(onUnauthorized).toHaveBeenCalledTimes(1);
  });

  it("a 401 carries the stamp read as its request went out, not the one when it answers", async () => {
    let answer!: (r: Response) => void;
    let stamp = 1;
    const onUnauthorized = vi.fn();
    const fetch = () => new Promise<Response>((resolve) => (answer = resolve));
    const env = createEnvironment({ fetch, wsUrl: "ws://x", persisted: true, onUnauthorized, stamp: () => stamp });
    const refused = run(env, query).catch((e: unknown) => e);
    stamp = 2; // a sign-in while the request is in flight
    answer(new Response("", { status: 401 }));
    expect(await refused).toBeInstanceOf(HttpError);
    expect(onUnauthorized.mock.calls).toEqual([[1]]);
  });

  it("a GraphQL error body with a non-auth status still reaches Relay as a response", async () => {
    const body = { errors: [{ message: "x", extensions: { code: "NOT_FOUND" } }] };
    const env = createEnvironment({ fetch: fakeFetch(400, body), wsUrl: "ws://x", persisted: true });
    expect(await run(env, query)).toEqual(body);
  });
});

/** A graphql-ws server in the test: acks, records every subscribe payload, lets the test push and drop. */
class FakeSocket {
  static OPEN = 1;
  static ackNext = true;
  static instances: FakeSocket[] = [];
  static subscribes: { id: string; payload: { variables: Record<string, unknown> } }[] = [];
  readyState = 0;
  protocol = "graphql-transport-ws";
  onopen: (() => void) | null = null;
  onmessage: ((e: { data: string }) => void) | null = null;
  onclose: ((e: { code: number; reason: string; wasClean: boolean }) => void) | null = null;
  onerror: ((e: unknown) => void) | null = null;
  constructor(readonly url: string) {
    FakeSocket.instances.push(this);
    queueMicrotask(() => {
      this.readyState = 1;
      this.onopen?.();
    });
  }
  send(raw: string) {
    const msg = JSON.parse(raw) as { type: string } & (typeof FakeSocket.subscribes)[number];
    if (msg.type === "connection_init" && FakeSocket.ackNext) this.push({ type: "connection_ack" });
    if (msg.type === "subscribe") FakeSocket.subscribes.push({ id: msg.id, payload: msg.payload });
  }
  push(msg: unknown) {
    queueMicrotask(() => this.onmessage?.({ data: JSON.stringify(msg) }));
  }
  close(code = 1000, reason = "") {
    this.drop(code, reason);
  }
  drop(code: number, reason = "") {
    this.readyState = 3;
    this.onclose?.({ code, reason, wasClean: code === 1000 });
  }
}

/** A bounded poll on real timers: fails the test when `cond` is still false after `ms`. */
const until = (cond: () => boolean, ms = 30_000) =>
  vi.waitFor(
    () => {
      if (!cond()) throw new Error("timed out");
    },
    { timeout: ms, interval: 10 },
  );

/** A negative check's flush: every pending answer and every timer due within `ms` run on fake time, then the clock is real again. */
async function pastWindow(ms: number) {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await vi.advanceTimersByTimeAsync(ms);
  } finally {
    vi.useRealTimers();
  }
}

describe("createEnvironment subscriptions", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    FakeSocket.instances = [];
    FakeSocket.subscribes = [];
    FakeSocket.ackNext = true;
  });

  it("resubscribes after a reconnect with the last seq it saw", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false });
    const seen: unknown[] = [];
    const sub = env
      .getNetwork()
      .execute(changes, { afterSeq: 5 }, {})
      .subscribe({ next: (r) => seen.push(r) });

    await until(() => FakeSocket.subscribes.length === 1);
    const first = FakeSocket.subscribes[0]!;
    expect(first.payload.variables.afterSeq).toBe(5);
    FakeSocket.instances[0]!.push({ id: first.id, type: "next", payload: { data: { changes: { seq: 7 } } } });
    await until(() => seen.length === 1);

    FakeSocket.instances[0]!.drop(1006);
    await until(() => FakeSocket.subscribes.length === 2);
    expect(FakeSocket.instances).toHaveLength(2);
    expect(FakeSocket.subscribes[1]!.payload.variables.afterSeq).toBe(7);
    sub.unsubscribe();
  });

  it("reports connected and every disconnect, including attempts that never connect", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const states: string[] = [];
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false, onConnection: (s) => states.push(s) });
    const sub = env.getNetwork().execute(changes, { afterSeq: 0 }, {}).subscribe({});
    await until(() => states.length === 1);
    expect(states).toEqual(["connected"]);
    FakeSocket.ackNext = false; // the next socket closes before the ack, as a refused upgrade does
    FakeSocket.instances[0]!.drop(1006);
    await until(() => FakeSocket.instances.length === 2);
    FakeSocket.instances[1]!.drop(1006);
    FakeSocket.ackNext = true;
    await until(() => states.at(-1) === "connected" && states.length === 4);
    expect(states).toEqual(["connected", "disconnected", "disconnected", "connected"]);
    sub.unsubscribe();
  });

  it("a clean close (1000, the idle client closing its socket) is not a disconnect", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const states: string[] = [];
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false, onConnection: (s) => states.push(s) });
    const sub = env.getNetwork().execute(changes, { afterSeq: 0 }, {}).subscribe({});
    await until(() => states.length === 1);
    FakeSocket.instances[0]!.drop(1000);
    await until(() => states.length === 2);
    expect(states).toEqual(["connected", "connected"]);
    FakeSocket.instances[1]!.drop(1006);
    await until(() => states.length === 3);
    expect(states).toEqual(["connected", "connected", "disconnected"]);
    sub.unsubscribe();
  });

  it("an event without a seq keeps the last seq for the resubscribe", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false });
    const seen: unknown[] = [];
    const sub = env
      .getNetwork()
      .execute(changes, { afterSeq: 5 }, {})
      .subscribe({ next: (r) => seen.push(r) });
    await until(() => FakeSocket.subscribes.length === 1);
    const first = FakeSocket.subscribes[0]!;
    FakeSocket.instances[0]!.push({ id: first.id, type: "next", payload: { data: { changes: { seq: 9 } } } });
    FakeSocket.instances[0]!.push({ id: first.id, type: "next", payload: { data: { changes: { seq: null } } } });
    await until(() => seen.length === 2);
    FakeSocket.instances[0]!.drop(1006);
    await until(() => FakeSocket.subscribes.length === 2);
    expect(FakeSocket.subscribes[1]!.payload.variables.afterSeq).toBe(9);
    sub.unsubscribe();
  });

  it("SESSION_ENDED ends the subscription with a 401 error and no resubscribe, but raises no banner: HTTP decides", async () => {
    for (const type of ["error", "next"] as const) {
      FakeSocket.instances = [];
      FakeSocket.subscribes = [];
      vi.stubGlobal("WebSocket", FakeSocket);
      const onUnauthorized = vi.fn();
      const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false, onUnauthorized });
      const ended: unknown[] = [];
      env
        .getNetwork()
        .execute(changes, { afterSeq: 0 }, {})
        .subscribe({ error: (e: unknown) => ended.push(e) });
      await until(() => FakeSocket.subscribes.length === 1);
      const errors = [{ message: "the session ended", extensions: { code: "SESSION_ENDED" } }];
      FakeSocket.instances[0]!.push({ id: FakeSocket.subscribes[0]!.id, type, payload: type === "error" ? errors : { errors } });
      await until(() => ended.length === 1);
      await pastWindow(50);
      expect((ended[0] as HttpError).status).toBe(401);
      expect(onUnauthorized).not.toHaveBeenCalled();
      expect(FakeSocket.subscribes).toHaveLength(1);
    }
  });

  it("a stream the hub completes reaches the caller as complete, not subscribed again here: the change feed restarts on it", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false });
    let completed = 0;
    env
      .getNetwork()
      .execute(changes, { afterSeq: 0 }, {})
      .subscribe({ complete: () => void completed++ });
    await until(() => FakeSocket.subscribes.length === 1);
    FakeSocket.instances[0]!.push({ id: FakeSocket.subscribes[0]!.id, type: "complete" });
    await until(() => completed === 1);
    await pastWindow(50);
    expect(FakeSocket.subscribes).toHaveLength(1);
  });

  it("a stream that ended closes its idle socket before the restart delay, so the resubscribe is a new handshake", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false });
    env
      .getNetwork()
      .execute(changes, { afterSeq: 0 }, {})
      .subscribe({ error: () => {} });
    await until(() => FakeSocket.subscribes.length === 1);
    FakeSocket.instances[0]!.push({ id: FakeSocket.subscribes[0]!.id, type: "error", payload: [{ message: "ended", extensions: { code: "SESSION_ENDED" } }] });
    await until(() => FakeSocket.instances[0]!.readyState === 3, 900); // the feed restarts after 1 s
    const sub = env.getNetwork().execute(changes, { afterSeq: 0 }, {}).subscribe({});
    await until(() => FakeSocket.subscribes.length === 2);
    expect(FakeSocket.instances).toHaveLength(2);
    sub.unsubscribe();
  });

  it("while the session is not signed in no handshake goes out, a dropped socket is not redialled; the sign-in dials", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    let signedIn = false;
    const listeners = new Set<() => void>();
    const connectable = { now: () => signedIn, subscribe: (l: () => void) => (listeners.add(l), () => void listeners.delete(l)) };
    const flip = (v: boolean) => {
      signedIn = v;
      for (const l of [...listeners]) l();
    };
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: false, connectable });
    const sub = env.getNetwork().execute(changes, { afterSeq: 0 }, {}).subscribe({});
    await pastWindow(50);
    expect(FakeSocket.instances).toHaveLength(0); // signed out: no handshake the hub would refuse with 401
    flip(true);
    await until(() => FakeSocket.subscribes.length === 1);
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
    try {
      flip(false); // the session went; the socket drops before the client lets it go
      FakeSocket.instances[0]!.drop(1006);
      await vi.advanceTimersByTimeAsync(900); // past the first retry wait (500 ms)
    } finally {
      vi.useRealTimers();
    }
    expect(FakeSocket.instances).toHaveLength(1);
    flip(true);
    await until(() => FakeSocket.subscribes.length === 2);
    expect(FakeSocket.instances).toHaveLength(2);
    sub.unsubscribe();
  });

  it("production subscribes by persisted id", async () => {
    vi.stubGlobal("WebSocket", FakeSocket);
    const env = createEnvironment({ fetch: fakeFetch(), wsUrl: "ws://localhost/graphql", persisted: true });
    const sub = env.getNetwork().execute(changes, { afterSeq: 0 }, {}).subscribe({});
    await until(() => FakeSocket.subscribes.length === 1);
    expect(FakeSocket.subscribes[0]!.payload).toEqual({ id: "s1", query: "", variables: { afterSeq: 0 } });
    sub.unsubscribe();
  });
});

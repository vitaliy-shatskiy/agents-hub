// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CeremonyError, enroll, enrollLink, signIn } from "./passkey";

const json = (status: number, body: unknown = {}) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const credential = { toJSON: () => ({ id: "c1", type: "public-key" }) };
const outcome = (p: Promise<unknown>) =>
  p.then(
    () => "ok",
    (e: unknown) => (e instanceof CeremonyError ? e.outcome : String(e)),
  );

let fetch: ReturnType<typeof vi.fn>;
let get: ReturnType<typeof vi.fn>;
let create: ReturnType<typeof vi.fn>;

beforeEach(() => {
  fetch = vi.fn();
  get = vi.fn(() => Promise.resolve(credential));
  create = vi.fn(() => Promise.resolve(credential));
  vi.stubGlobal("fetch", fetch);
  vi.stubGlobal("PublicKeyCredential", { parseRequestOptionsFromJSON: (o: unknown) => o, parseCreationOptionsFromJSON: (o: unknown) => o });
  Object.defineProperty(navigator, "credentials", { configurable: true, value: { get, create } });
});
afterEach(() => vi.unstubAllGlobals());

describe("signIn", () => {
  it("posts with the site header, sends the credential and the asked path, returns where to go", async () => {
    fetch.mockResolvedValueOnce(json(200, { challenge: "x" })).mockResolvedValueOnce(json(200, { returnTo: "/facts" }));
    expect(await signIn("/facts", new AbortController().signal)).toBe("/facts");
    const [path, init] = fetch.mock.calls[1]! as [string, RequestInit];
    expect(path).toBe("/auth/signin/complete");
    expect(new Headers(init.headers).get("X-AgentsHub-Site")).toBe("1");
    expect(JSON.parse(init.body as string)).toEqual({ credential: { id: "c1", type: "public-key" }, returnUrl: "/facts" });
    expect((get.mock.calls[0]![0] as CredentialRequestOptions).publicKey).toEqual({ challenge: "x" });
  });

  it("a Windows Hello cancel is a cancel, never an error; nothing is completed", async () => {
    fetch.mockResolvedValueOnce(json(200, {}));
    get.mockRejectedValueOnce(new DOMException("cancelled", "NotAllowedError"));
    expect(await outcome(signIn(null, new AbortController().signal))).toBe("cancelled");
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("a passkey the hub does not know is refused; no answer at all is unreachable", async () => {
    fetch.mockResolvedValueOnce(json(200, {})).mockResolvedValueOnce(json(401));
    expect(await outcome(signIn(null, new AbortController().signal))).toBe("refused");
    fetch.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    expect(await outcome(signIn(null, new AbortController().signal))).toBe("unreachable");
  });
});

describe("enroll", () => {
  it("a used or expired link is gone before Windows Hello asks", async () => {
    fetch.mockResolvedValueOnce(json(403));
    expect(await outcome(enroll("t", new AbortController().signal))).toBe("gone");
    expect(create).not.toHaveBeenCalled();
  });

  it("a link that expired while Windows Hello was open is expired (D123)", async () => {
    fetch.mockResolvedValueOnce(json(200, {})).mockResolvedValueOnce(json(410, { error: "link-used-or-expired" }));
    expect(await outcome(enroll("t", new AbortController().signal))).toBe("expired");
  });

  it("registers: the token and the credential go to complete", async () => {
    fetch.mockResolvedValueOnce(json(200, {})).mockResolvedValueOnce(new Response(null, { status: 204 }));
    expect(await outcome(enroll("tok", new AbortController().signal))).toBe("ok");
    expect(JSON.parse((fetch.mock.calls[1]![1] as RequestInit).body as string)).toEqual({ token: "tok", credential: { id: "c1", type: "public-key" } });
  });

  it("an empty fragment is no link", async () => {
    expect(await enrollLink("")).toBeNull();
    expect(fetch).not.toHaveBeenCalled();
  });

  it("a live link says when it stops working and the host it binds to; a refused one is no link", async () => {
    fetch.mockResolvedValueOnce(json(200, { rp: { id: "localhost" }, linkExpiresAt: "2026-10-09T14:10:00+00:00" }));
    expect(await enrollLink("t")).toEqual({ expiresAt: new Date("2026-10-09T14:10:00Z"), host: "localhost" });
    fetch.mockResolvedValueOnce(json(403));
    expect(await enrollLink("t")).toBeNull();
  });
});

// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { CeremonyError } from "./passkey";
import { stateOf, stepUp } from "./stepUp";

const json = (status: number, body: unknown = {}) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const credential = { toJSON: () => ({ id: "c1", type: "public-key" }) };
const outcome = (p: Promise<unknown>) =>
  p.then(
    () => "ok",
    (e: unknown) => (e instanceof CeremonyError ? e.outcome : String(e)),
  );

let fetch: Mock<(path: string, init?: RequestInit) => Promise<Response>>;
let get: Mock<(o?: CredentialRequestOptions) => Promise<unknown>>;

beforeEach(() => {
  fetch = vi.fn();
  get = vi.fn(() => Promise.resolve(credential));
  vi.stubGlobal("fetch", fetch);
  vi.stubGlobal("PublicKeyCredential", { parseRequestOptionsFromJSON: (o: unknown) => o });
  Object.defineProperty(navigator, "credentials", { configurable: true, value: { get } });
});
afterEach(() => vi.unstubAllGlobals());

describe("stepUp", () => {
  it("options -> get -> complete posts the target's action and subject unchanged, with the site header, and returns the grant", async () => {
    // A subject with a backslash and a non-ASCII letter (a directory key on Windows) must survive byte for byte.
    const target = { action: "switch-directory", subject: "c:\\users\\sam\\projets\\mémoire" };
    fetch.mockResolvedValueOnce(json(200, { challenge: "x" })).mockResolvedValueOnce(json(200, { grant: "g-1" }));
    expect(await stepUp(target, new AbortController().signal)).toBe("g-1");
    const [optionsPath, optionsInit] = fetch.mock.calls[0]! as [string, RequestInit];
    expect(optionsPath).toBe("/auth/stepup/options");
    expect(new Headers(optionsInit.headers).get("X-AgentsHub-Site")).toBe("1");
    expect(JSON.parse(optionsInit.body as string)).toEqual(target);
    expect((get.mock.calls[0]![0] as CredentialRequestOptions).publicKey).toEqual({ challenge: "x" });
    const [completePath, completeInit] = fetch.mock.calls[1]! as [string, RequestInit];
    expect(completePath).toBe("/auth/stepup/complete");
    expect(new Headers(completeInit.headers).get("X-AgentsHub-Site")).toBe("1");
    expect(JSON.parse(completeInit.body as string)).toEqual({ ...target, credential: { id: "c1", type: "public-key" } });
    expect((JSON.parse(completeInit.body as string) as { subject: string }).subject).toBe(target.subject);
  });

  it("a NotAllowedError is cancelled and nothing is completed", async () => {
    fetch.mockResolvedValueOnce(json(200, {}));
    get.mockRejectedValueOnce(new DOMException("cancelled", "NotAllowedError"));
    expect(await outcome(stepUp({ action: "add-passkey", subject: "new" }, new AbortController().signal))).toBe("cancelled");
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("a 401 on complete is refused", async () => {
    fetch.mockResolvedValueOnce(json(200, {})).mockResolvedValueOnce(json(401));
    expect(await outcome(stepUp({ action: "add-passkey", subject: "new" }, new AbortController().signal))).toBe("refused");
  });

  it("an abort while the passkey is asked is cancelled even when the answer comes back", async () => {
    const abort = new AbortController();
    fetch.mockResolvedValueOnce(json(200, {}));
    get.mockImplementationOnce(() => {
      abort.abort();
      return Promise.resolve(credential);
    });
    expect(await outcome(stepUp({ action: "remove-passkey", subject: "c1" }, abort.signal))).toBe("cancelled");
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("an abort while /auth/stepup/complete is in flight is cancelled: the grant is not handed on", async () => {
    const abort = new AbortController();
    fetch.mockResolvedValueOnce(json(200, {})).mockImplementationOnce(() => {
      abort.abort();
      return Promise.resolve(json(200, { grant: "g-late" }));
    });
    expect(await outcome(stepUp({ action: "remove-passkey", subject: "c1" }, abort.signal))).toBe("cancelled");
    expect(fetch).toHaveBeenCalledTimes(2);
  });

  it("no answer from the hub is unreachable; stateOf maps the outcomes", async () => {
    fetch.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    expect(await outcome(stepUp({ action: "remove-passkey", subject: "c1" }, new AbortController().signal))).toBe("unreachable");
    expect(stateOf(new CeremonyError("cancelled"))).toBe("cancelled");
    expect(stateOf(new CeremonyError("refused"))).toBe("refused");
    expect(stateOf(new CeremonyError("unreachable"))).toBe("failed");
    expect(stateOf(new Error("x"))).toBe("failed");
  });
});

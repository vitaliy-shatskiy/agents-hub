import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { session } from "../state";
import { readOnlySession, setReadOnly } from "../shell/readOnly";
import { toasts } from "../shell/toasts";
import type { PasskeyRow, PasskeysApi } from "./passkeysApi";
import { PasskeysPage } from "./PasskeysPage";

const json = (status: number, body: unknown = {}) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const credential = { toJSON: () => ({ id: "cred", type: "public-key" }) };

const start: PasskeyRow[] = [
  { id: "P1", credentialId: "c1", name: "Windows Hello", hostname: "localhost", createdAt: "2026-10-01T10:00:00Z", lastUsedAt: "2026-10-09T09:00:00Z", thisSession: true, removable: true },
  { id: "P2", credentialId: "c2", name: "Security key", hostname: "localhost", createdAt: "2026-10-02T10:00:00Z", lastUsedAt: null, thisSession: false, removable: true },
  { id: "P3", credentialId: "c3", name: "Phone", hostname: "hub.example", createdAt: "2026-10-03T10:00:00Z", lastUsedAt: null, thisSession: false, removable: false },
];
const added: PasskeyRow = { id: "P4", credentialId: "c4", name: "Security key 2", hostname: "localhost", createdAt: "2026-10-09T12:00:00Z", lastUsedAt: null, thisSession: false, removable: true };

function fakeApi() {
  let items = [...start];
  const api = {
    list: vi.fn(() => Promise.resolve({ items: [...items], hostnames: new Set(items.map((i) => i.hostname)).size })),
    remove: vi.fn((id: string, _grant: string) => {
      const r = items.find((i) => i.id === id)!;
      items = items.filter((i) => i.id !== id);
      return Promise.resolve({ name: r.name, hostname: r.hostname, thisSession: r.thisSession });
    }),
  } satisfies PasskeysApi;
  return { api, add: () => items.push(added) };
}

function prompt() {
  let answer: (v: unknown) => void = () => undefined;
  const fn = vi.fn(
    (o: { signal?: AbortSignal }) =>
      new Promise((resolve, reject) => {
        answer = resolve;
        o.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
      }),
  );
  return { fn, answer: () => actAsync(() => answer(credential)) };
}

let fetch: Mock<(path: string, init: RequestInit) => Promise<Response>>;
let calls: { path: string; body: Record<string, unknown> }[];
let get: ReturnType<typeof prompt>;
let create: ReturnType<typeof prompt>;
let world: ReturnType<typeof fakeApi>;
let grants: number;

beforeEach(() => {
  calls = [];
  grants = 0;
  world = fakeApi();
  fetch = vi.fn((path: string, init: RequestInit) => {
    const body = JSON.parse(init.body as string) as Record<string, unknown>;
    calls.push({ path, body });
    switch (path) {
      case "/auth/stepup/options":
        return Promise.resolve(json(200, { challenge: "ch" }));
      case "/auth/stepup/complete":
        return Promise.resolve(json(200, { grant: `g${++grants}` }));
      case "/auth/passkeys/options":
        return Promise.resolve(json(200, { challenge: "cr" }));
      case "/auth/passkeys/complete":
        world.add();
        return Promise.resolve(new Response(null, { status: 204 }));
      default:
        return Promise.resolve(json(404));
    }
  });
  get = prompt();
  create = prompt();
  vi.stubGlobal("fetch", fetch);
  vi.stubGlobal("PublicKeyCredential", { parseRequestOptionsFromJSON: (o: unknown) => o, parseCreationOptionsFromJSON: (o: unknown) => o });
  Object.defineProperty(navigator, "credentials", { configurable: true, value: { get: get.fn, create: create.fn } });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

async function page() {
  render(
    <PasskeysPage api={world.api}>
      {(s) => (
        <>
          {s.main}
          {s.right}
        </>
      )}
    </PasskeysPage>,
  );
  await screen.findByText("Windows Hello");
}
/** The table row: the inspector and the dialog may print the name too. */
const row = (name: string) =>
  screen
    .getAllByText(name)
    .map((e) => e.closest("tr"))
    .find((r) => r !== null) as HTMLElement;
const paths = () => calls.map((c) => c.path);
const dialog = () => screen.getByRole("dialog");
const button = (name: string | RegExp, within_: HTMLElement = document.body) => within(within_).getByRole("button", { name });
const inspector = () => screen.getByRole("region", { name: "Inspector" });

describe("Settings > Passkeys (D118, D119)", () => {
  it("lists the passkeys with their count, this session's chip and mono dates", async () => {
    await page();
    expect(screen.getAllByText("3 passkeys for 2 hostnames")[0]).toBeTruthy();
    expect(within(row("Windows Hello")).getByText("this session")).toBeTruthy();
    expect(within(row("Windows Hello")).getByText("09.10.2026", { exact: false })).toBeTruthy();
    expect(within(row("Security key")).getByText("not yet")).toBeTruthy();
  });

  it("last passkey of a hostname: Remove disabled with the sentence", async () => {
    await page();
    await userEvent.click(row("Phone"));
    const sentence = "Add another passkey for hub.example first. To recover without one: aghub site enroll in an elevated session.";
    const details = screen.getByRole("complementary", { name: "Details" });
    const remove = button(/^Remove/, inspector()) as HTMLButtonElement;
    expect(remove.disabled).toBe(true);
    expect(remove.closest("[title]")?.getAttribute("title")).toBe(sentence);
    expect(within(details).getByText(sentence)).toBeTruthy();
    fireEvent.keyDown(window, { key: "Delete" });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(fetch).not.toHaveBeenCalled();
  });

  it("hints the write keys only where they act: Remove on a removable selection, none in a read-only session", async () => {
    const hints = () => document.querySelector("[data-footer-hints]")?.textContent ?? "";
    await page();
    expect(hints()).toContain("AltInsertadd");
    expect(hints()).not.toContain("Deleteremove");
    await userEvent.click(row("Phone"));
    expect(hints()).not.toContain("Deleteremove");
    await userEvent.click(row("Security key"));
    expect(hints()).toContain("Deleteremove");
    act(() => setReadOnly("2099-01-01T00:00:00Z", new Date()));
    try {
      expect(hints()).toContain("↑↓select");
      expect(hints()).not.toContain("add");
      expect(hints()).not.toContain("remove");
    } finally {
      act(() => readOnlySession.set(null));
    }
  });

  it("remove asks a fresh passkey for that credentialId and cancel keeps the dialog", async () => {
    await page();
    await userEvent.click(row("Security key"));
    await userEvent.click(button(/^Remove/, inspector()));
    expect(within(dialog()).getByText("It will no longer sign in to Agents Hub.")).toBeTruthy();
    expect(within(dialog()).queryByText("You stay signed in.")).toBeNull();
    expect(document.activeElement).toBe(button(/^Cancel/, dialog()));
    await userEvent.click(button(/^Remove with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    expect(calls[0]).toEqual({ path: "/auth/stepup/options", body: { action: "remove-passkey", subject: "c2" } });
    expect(within(dialog()).getByText("Confirm in Windows Hello...")).toBeTruthy();
    expect((button(/^Remove with passkey/, dialog()) as HTMLButtonElement).disabled).toBe(true);
    await userEvent.click(button(/^Cancel/, dialog()));
    expect(await within(dialog()).findByText("Cancelled. Nothing changed.")).toBeTruthy();
    expect(world.api.remove).not.toHaveBeenCalled();
    expect(paths()).toEqual(["/auth/stepup/options"]);
    await userEvent.click(button(/^Cancel/, dialog()));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(row("Security key")).toBeTruthy();
  });

  it("remove done removes the row and says you stay signed in", async () => {
    await page();
    await userEvent.click(row("Windows Hello"));
    fireEvent.keyDown(window, { key: "Delete" });
    expect(within(dialog()).getByText("You stay signed in.")).toBeTruthy();
    await userEvent.click(button(/^Remove with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    await get.answer();
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(calls[1]).toEqual({ path: "/auth/stepup/complete", body: { action: "remove-passkey", subject: "c1", credential: { id: "cred", type: "public-key" } } });
    expect(world.api.remove).toHaveBeenCalledWith("P1", "g1");
    expect(await screen.findByText("Removed: Windows Hello, for localhost. You stay signed in.")).toBeTruthy();
    expect(screen.queryByText("Windows Hello")).toBeNull();
    expect(screen.getAllByText("2 passkeys for 2 hostnames")[0]).toBeTruthy();
  });

  it("a passkey the hub does not accept says so and removes nothing", async () => {
    fetch.mockImplementation((path: string, init: RequestInit) => {
      calls.push({ path, body: JSON.parse(init.body as string) as Record<string, unknown> });
      return Promise.resolve(path === "/auth/stepup/options" ? json(200, {}) : json(401));
    });
    await page();
    await userEvent.click(row("Security key"));
    await userEvent.click(button(/^Remove/, inspector()));
    await userEvent.click(button(/^Remove with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    await get.answer();
    expect(await within(dialog()).findByText("Passkey not accepted. Try again.")).toBeTruthy();
    expect(world.api.remove).not.toHaveBeenCalled();
  });

  it("add shows waiting then added", async () => {
    await page();
    await userEvent.click(button(/^Add a passkey/));
    expect(within(dialog()).getByText("Confirm with a passkey you already have")).toBeTruthy();
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    expect(calls[0]).toEqual({ path: "/auth/stepup/options", body: { action: "add-passkey", subject: "new" } });
    expect(within(dialog()).getByText("Confirm in Windows Hello...")).toBeTruthy();
    await get.answer();
    // The browser opens the creation prompt only on a user gesture, so step 2 waits for its own press.
    await userEvent.click(await within(dialog()).findByRole("button", { name: /^Create passkey/ }));
    expect(create.fn).toHaveBeenCalledTimes(1);
    expect(calls.find((c) => c.path === "/auth/passkeys/options")?.body).toEqual({ grant: "g1" });
    expect(within(dialog()).getByText("Confirm in Windows Hello...")).toBeTruthy();
    await create.answer();
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await screen.findByText("Added: Security key 2, for localhost.")).toBeTruthy();
    expect(row("Security key 2")).toBeTruthy();
    expect(paths()).toEqual(["/auth/stepup/options", "/auth/stepup/complete", "/auth/passkeys/options", "/auth/passkeys/complete"]);
  });

  it("in a read-only session Alt+Insert and Delete open no dialog and say why", async () => {
    await page();
    await userEvent.click(row("Security key"));
    toasts.set([]);
    act(() => setReadOnly("2099-01-01T00:00:00Z", new Date()));
    try {
      expect(fireEvent.keyDown(document.body, { key: "Insert", altKey: true })).toBe(false);
      expect(fireEvent.keyDown(document.body, { key: "Delete" })).toBe(false);
      expect(screen.queryByRole("dialog")).toBeNull();
      expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
    } finally {
      act(() => readOnlySession.set(null));
    }
  });

  it("add is two steps in one dialog and cancel at either changes nothing", async () => {
    await page();
    fireEvent.keyDown(window, { key: "Insert", altKey: true });
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalledTimes(1));
    await userEvent.click(button(/^Cancel/, dialog()));
    expect(await within(dialog()).findByText("Cancelled. Nothing changed.")).toBeTruthy();
    expect(button(/^Confirm with passkey/, dialog())).toBeTruthy();
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalledTimes(2));
    await get.answer();
    await userEvent.click(await within(dialog()).findByRole("button", { name: /^Create passkey/ }));
    expect(create.fn).toHaveBeenCalledTimes(1);
    await userEvent.click(button(/^Cancel/, dialog()));
    expect(await within(dialog()).findByText("Cancelled. Nothing was added.")).toBeTruthy();
    expect(button(/^Create passkey/, dialog())).toBeTruthy();
    await userEvent.click(button(/^Cancel/, dialog()));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(paths()).not.toContain("/auth/passkeys/complete");
    expect(world.api.list).toHaveBeenCalledTimes(1);
    expect(screen.getAllByRole("row")).toHaveLength(4);
    expect(screen.getAllByText("3 passkeys for 2 hostnames")[0]).toBeTruthy();
    expect(screen.getByText("Cancelled. Nothing changed.")).toBeTruthy();
  });

  it("step 1 expired returns to step 1", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-10-09T12:00:00Z"));
    await page();
    await userEvent.click(button(/^Add a passkey/));
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    await get.answer();
    const createButton = await within(dialog()).findByRole("button", { name: /^Create passkey/ });
    vi.setSystemTime(new Date("2026-10-09T12:02:01Z")); // Past StepUpGrants.Lifetime (two minutes).
    await userEvent.click(createButton);
    expect(await within(dialog()).findByText("Confirmation expired after 2 minutes. Confirm again.")).toBeTruthy();
    expect(button(/^Confirm with passkey/, dialog())).toBeTruthy();
    expect(within(dialog()).queryByRole("button", { name: /^Create passkey/ })).toBeNull();
    expect(paths()).not.toContain("/auth/passkeys/options");
    expect(create.fn).not.toHaveBeenCalled();
  });

  it("a grant the hub no longer takes at step 2 returns to step 1", async () => {
    fetch.mockImplementation((path: string, init: RequestInit) => {
      calls.push({ path, body: JSON.parse(init.body as string) as Record<string, unknown> });
      return Promise.resolve(path === "/auth/passkeys/options" ? json(403) : path === "/auth/stepup/complete" ? json(200, { grant: "g1" }) : json(200, {}));
    });
    await page();
    await userEvent.click(button(/^Add a passkey/));
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    await get.answer();
    await userEvent.click(await within(dialog()).findByRole("button", { name: /^Create passkey/ }));
    expect(await within(dialog()).findByText("Confirmation expired after 2 minutes. Confirm again.")).toBeTruthy();
    expect(button(/^Confirm with passkey/, dialog())).toBeTruthy();
    expect(create.fn).not.toHaveBeenCalled();
  });

  it("no second passkey ceremony while an add runs", async () => {
    await page();
    await userEvent.click(row("Security key"));
    await userEvent.click(button(/^Add a passkey/));
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    await get.answer();
    await userEvent.click(await within(dialog()).findByRole("button", { name: /^Create passkey/ }));
    fireEvent.keyDown(window, { key: "Delete" });
    fireEvent.keyDown(window, { key: "Insert", altKey: true });
    expect(screen.getAllByRole("dialog")).toHaveLength(1);
    expect((button(/^Create passkey/, dialog()) as HTMLButtonElement).disabled).toBe(true);
    expect(get.fn).toHaveBeenCalledTimes(1);
  });
});

async function toStep2() {
  await page();
  await userEvent.click(button(/^Add a passkey/));
  await userEvent.click(button(/^Confirm with passkey/, dialog()));
  await waitFor(() => expect(get.fn).toHaveBeenCalled());
  await get.answer();
  await userEvent.click(await within(dialog()).findByRole("button", { name: /^Create passkey/ }));
}
const footerStart = () => dialog().querySelector(".ah-dialog__footer-start")!;

describe("Settings > Passkeys: a spent confirmation is never offered again (D185)", () => {
  it("after a step-2 cancel the next Create returns to step 1: the confirmation was used", async () => {
    await toStep2();
    await userEvent.click(button(/^Cancel/, dialog()));
    expect(await within(footerStart() as HTMLElement).findByText("Cancelled. Nothing was added.")).toBeTruthy();
    await userEvent.click(button(/^Create passkey/, dialog()));
    expect(await within(footerStart() as HTMLElement).findByText("The confirmation was used. Confirm again.")).toBeTruthy();
    expect(within(dialog()).queryByText("Confirmation expired after 2 minutes. Confirm again.")).toBeNull();
    expect(button(/^Confirm with passkey/, dialog())).toBeTruthy();
    expect(paths().filter((p) => p === "/auth/passkeys/options")).toHaveLength(1);
  });

  it("a step-2 failure returns to step 1 and asks to confirm again, never Try again", async () => {
    fetch.mockImplementation((path: string, init: RequestInit) => {
      calls.push({ path, body: JSON.parse(init.body as string) as Record<string, unknown> });
      if (path === "/auth/stepup/complete") return Promise.resolve(json(200, { grant: "g1" }));
      if (path === "/auth/passkeys/complete") return Promise.resolve(json(400, { error: "attestation-failed" }));
      return Promise.resolve(json(200, {}));
    });
    await toStep2();
    await create.answer();
    expect(await within(dialog()).findByText("Passkey not added. Confirm again.")).toBeTruthy();
    expect(within(dialog()).queryByText(/Try again/)).toBeNull();
    expect(button(/^Confirm with passkey/, dialog())).toBeTruthy();
    expect(within(dialog()).queryByRole("button", { name: /^Create passkey/ })).toBeNull();
    expect(world.api.list).toHaveBeenCalledTimes(1);
  });

  it("cancel while step 1's completion is in flight stays on step 1: nothing changed", async () => {
    let complete: (r: Response) => void = () => undefined;
    fetch.mockImplementation((path: string, init: RequestInit) => {
      calls.push({ path, body: JSON.parse(init.body as string) as Record<string, unknown> });
      if (path === "/auth/stepup/complete") return new Promise<Response>((r) => (complete = r));
      return Promise.resolve(json(200, {}));
    });
    await page();
    await userEvent.click(button(/^Add a passkey/));
    await userEvent.click(button(/^Confirm with passkey/, dialog()));
    await waitFor(() => expect(get.fn).toHaveBeenCalled());
    await get.answer();
    await waitFor(() => expect(paths()).toContain("/auth/stepup/complete"));
    await userEvent.click(button(/^Cancel/, dialog()));
    await actAsync(() => complete(json(200, { grant: "g1" })));
    expect(await within(dialog()).findByText("Cancelled. Nothing changed.")).toBeTruthy();
    expect(button(/^Confirm with passkey/, dialog())).toBeTruthy();
    expect(within(dialog()).queryByRole("button", { name: /^Create passkey/ })).toBeNull();
  });

  it("a 401 from the creation options raises the signed-out banner", async () => {
    session.set("signedIn");
    fetch.mockImplementation((path: string, init: RequestInit) => {
      calls.push({ path, body: JSON.parse(init.body as string) as Record<string, unknown> });
      if (path === "/auth/stepup/complete") return Promise.resolve(json(200, { grant: "g1" }));
      if (path === "/auth/passkeys/options") return Promise.resolve(json(401));
      return Promise.resolve(json(200, {}));
    });
    try {
      await toStep2();
      await waitFor(() => expect(session.get()).toBe("expired"));
      expect(create.fn).not.toHaveBeenCalled();
    } finally {
      session.set("unknown");
    }
  });
});

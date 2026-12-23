// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";

const passkey = vi.hoisted(() => ({ signIn: vi.fn(), enroll: vi.fn(), enrollLink: vi.fn(), signOut: vi.fn() }));
vi.mock("./passkey", async (orig) => ({ ...(await orig<typeof import("./passkey")>()), ...passkey }));

const { CeremonyError } = await import("./passkey");
const { SignInPage } = await import("./SignInPage");
const { EnrollPage } = await import("./EnrollPage");
const { SessionExpiredBanner } = await import("./SessionExpiredBanner");
const { location$ } = await import("../routes");
const { saves } = await import("../state");

const present = <T,>(e: T | null): T => {
  if (!e) throw new Error("not yet");
  return e;
};

const live = (ms = 9 * 60_000) => ({ expiresAt: new Date(Date.now() + ms), host: "localhost" });

function pending<T>() {
  let settle!: { resolve: (v: T) => void; reject: (e: unknown) => void };
  const promise = new Promise<T>((resolve, reject) => (settle = { resolve, reject }));
  return { promise, ...settle };
}

beforeEach(() => {
  Object.values(passkey).forEach((f) => f.mockReset());
  history.replaceState(null, "", "/signin?next=%2Ffacts");
  location$.set("/signin?next=%2Ffacts");
});

describe("SignInPage", () => {
  it("waits on Windows Hello with the button disabled and Cancel, then goes where the hub says (D122); the old session's Saves go", async () => {
    saves.hold();
    await saves.save({ label: "stale", send: vi.fn() });
    const hello = pending<string>();
    passkey.signIn.mockReturnValue(hello.promise);
    render(<SignInPage />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    expect(passkey.signIn.mock.calls[0]![0]).toBe("/facts");
    expect(screen.getByText("Confirm in Windows Hello...")).toBeTruthy();
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Sign in with passkey" }).disabled).toBe(true);
    expect(screen.getByRole("button", { name: /Cancel/ })).toBeTruthy();
    hello.resolve("/facts");
    await vi.waitFor(() => expect(location$.get()).toBe("/facts"), { timeout: 30_000 });
    expect(saves.waiting()).toEqual([]);
  });

  it("a return path that is not this site's goes to Tasks, both ways (D122)", async () => {
    history.replaceState(null, "", "/signin?next=%2F%2Fevil.example");
    passkey.signIn.mockResolvedValue("https://evil.example/");
    render(<SignInPage />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    expect(passkey.signIn.mock.calls[0]![0]).toBe("/tasks");
    await vi.waitFor(() => expect(location$.get()).toBe("/tasks"), { timeout: 30_000 });
  });

  it("Esc cancels: a neutral line, no error, the button back", async () => {
    passkey.signIn.mockImplementation((_r: unknown, signal: AbortSignal) => new Promise((_, reject) => signal.addEventListener("abort", () => reject(new CeremonyError("cancelled")))));
    render(<SignInPage />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    await userEvent.keyboard("{Escape}");
    expect(await screen.findByText("Cancelled. Nothing changed.")).toBeTruthy();
    expect(screen.queryByRole("alert")).toBeNull();
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Sign in with passkey" }).disabled).toBe(false);
  });

  it("always says how to register a passkey, before any try and with no word about whether one exists", () => {
    const { container } = render(<SignInPage />);
    const foot = container.querySelector(".ah-gate__foot")!.textContent;
    expect(foot).toContain("First visit, or no passkey any more?");
    expect(foot).toContain("aghub site enroll");
  });

  it("refused: an error that says what to do and the recovery path in the footer", async () => {
    passkey.signIn.mockRejectedValue(new CeremonyError("refused"));
    const { container } = render(<SignInPage />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    expect((await screen.findByRole("alert")).textContent).toContain("Passkey not accepted");
    expect(container.querySelector(".ah-gate__foot")!.textContent).toContain("aghub site enroll");
  });

  it("hub unreachable: the banner with Retry, the button disabled", async () => {
    passkey.signIn.mockRejectedValue(new CeremonyError("unreachable"));
    render(<SignInPage />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    expect((await screen.findByRole("alert")).textContent).toContain("Hub unreachable");
    expect(screen.getByRole("button", { name: "Retry" })).toBeTruthy();
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Sign in with passkey" }).disabled).toBe(true);
  });
});

describe("EnrollPage", () => {
  beforeEach(() => history.replaceState(null, "", "/enroll#tok"));

  it("a used or expired link: the error and the exact command, no register button", async () => {
    passkey.enrollLink.mockResolvedValue(null);
    render(<EnrollPage />);
    expect(await screen.findByText(/already used or has expired/)).toBeTruthy();
    expect(screen.getByText("aghub site enroll")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Register passkey" })).toBeNull();
    expect(passkey.enrollLink).toHaveBeenCalledWith("tok");
  });

  it("the token leaves the address bar and the history entry as it is read", () => {
    passkey.enrollLink.mockResolvedValue(live());
    render(<EnrollPage />);
    expect(window.location.hash).toBe("");
    expect(window.location.pathname).toBe("/enroll");
    expect(passkey.enrollLink).toHaveBeenCalledWith("tok");
  });

  it("registers with the token of the fragment, then opens the shell in place of the enrolment entry", async () => {
    passkey.enrollLink.mockResolvedValue(live());
    passkey.enroll.mockResolvedValue(undefined);
    render(<EnrollPage />);
    const entries = history.length;
    expect(screen.getByText("localhost")).toBeTruthy();
    await userEvent.click(await screen.findByRole("button", { name: "Register passkey" }));
    expect(passkey.enroll.mock.calls[0]![0]).toBe("tok");
    expect(await screen.findByText("Passkey registered")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Open Agents Hub" }));
    expect(location$.get()).toBe("/tasks");
    expect(history.length).toBe(entries);
  });

  it("the link's countdown in mm:ss, amber in its last minute, and the host it binds to", async () => {
    passkey.enrollLink.mockResolvedValue(live(8 * 60_000 + 41_500));
    const first = render(<EnrollPage />);
    const countdown = await vi.waitFor(() => present(first.container.querySelector("[data-countdown]")), { timeout: 30_000 });
    expect(countdown.textContent).toBe("valid 08:41 more");
    expect(countdown.className).not.toContain("text-warning");
    first.unmount();
    history.replaceState(null, "", "/enroll#tok");
    passkey.enrollLink.mockResolvedValue(live(30_000));
    const last = render(<EnrollPage />);
    expect((await vi.waitFor(() => present(last.container.querySelector("[data-countdown]")), { timeout: 30_000 })).className).toContain("text-warning");
  });

  it("the link runs out while Windows Hello is open: the request is cancelled and the page shows expired (D123)", async () => {
    passkey.enrollLink.mockResolvedValue(live(1_200));
    passkey.enroll.mockImplementation((_t: unknown, signal: AbortSignal) => new Promise((_, reject) => signal.addEventListener("abort", () => reject(new CeremonyError("cancelled")))));
    render(<EnrollPage />);
    await userEvent.click(await screen.findByRole("button", { name: "Register passkey" }));
    expect(await screen.findByText(/expired while Windows Hello was open/)).toBeTruthy();
  });

  it("a link that went while Windows Hello was open shows the expired state (D123)", async () => {
    passkey.enrollLink.mockResolvedValue(live());
    passkey.enroll.mockRejectedValue(new CeremonyError("expired"));
    render(<EnrollPage />);
    await userEvent.click(await screen.findByRole("button", { name: "Register passkey" }));
    expect(await screen.findByText(/expired while Windows Hello was open, so nothing was registered/)).toBeTruthy();
    expect(screen.getByText("aghub site enroll")).toBeTruthy();
  });
});

describe("SessionExpiredBanner (D120, D121)", () => {
  it("says so, signs in where the owner is, and reports success", async () => {
    const hello = pending<string>();
    passkey.signIn.mockReturnValue(hello.promise);
    const onSignedIn = vi.fn();
    render(<SessionExpiredBanner onSignedIn={onSignedIn} />);
    expect(screen.getByRole("status").textContent).toContain("Signed out - sign in to save changes");
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    expect(screen.getByRole("status").textContent).toContain("Confirm in Windows Hello...");
    hello.resolve("/tasks");
    await vi.waitFor(() => expect(onSignedIn).toHaveBeenCalledTimes(1), { timeout: 30_000 });
    expect(location$.get()).toBe("/signin?next=%2Ffacts");
  });

  it("a refused passkey turns it into an error with what to do", async () => {
    passkey.signIn.mockRejectedValue(new CeremonyError("refused"));
    render(<SessionExpiredBanner onSignedIn={vi.fn()} />);
    await userEvent.click(screen.getByRole("button", { name: "Sign in with passkey" }));
    expect((await screen.findByRole("alert")).textContent).toContain("Passkey not accepted");
  });
});

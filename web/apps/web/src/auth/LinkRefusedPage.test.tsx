// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it } from "vitest";
import { App, location$, navigate } from "../routes";

/** The hub answers a refused link with this page and the reason in a meta (SiteHosting.Links.cs). */
function openRefused(reason: string | null) {
  if (reason !== null) {
    const meta = document.createElement("meta");
    meta.name = "signin-link-refused";
    meta.content = reason;
    document.head.append(meta);
  }
  navigate("/signin-link?token=t0k", true);
  render(<App />);
}

afterEach(() => document.querySelector('meta[name="signin-link-refused"]')?.remove());

describe("a refused read-only sign-in link", () => {
  it("a hub without a user: what is missing, the command, the way to the sign-in page", async () => {
    openRefused("no-site-user");

    expect(screen.getByRole("heading", { name: "This hub has no passkey yet" })).toBeTruthy();
    expect(screen.getByText("aghub site enroll")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Open the sign-in page" }));

    expect(location$.get()).toBe("/signin");
  });

  it("a used or expired link: the command that prints a new one", () => {
    openRefused("link-used-or-expired");

    expect(screen.getByRole("heading", { name: "This sign-in link does not work any more" })).toBeTruthy();
    expect(screen.getByText("aghub site signin-link")).toBeTruthy();
  });

  it("without a reason the address is the sign-in page", () => {
    openRefused(null);

    expect(screen.getByRole("heading", { name: "Sign in with your passkey" })).toBeTruthy();
  });
});

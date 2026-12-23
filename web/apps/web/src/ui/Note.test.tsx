// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Note, Provenance, SessionChip } from "./Note";

describe("Provenance", () => {
  it("prints author, session, account, model, tokens and time in that order", () => {
    const { container } = render(<Provenance who="agent" kind="agent" session="s:9c1e" account="acme" model="opus" tokens={42} at="09.10.2026 10:00" />);
    const parts = [...container.querySelector(".ah-prov")!.children].map((c) => c.textContent);
    expect(parts).toEqual(["agent", "s:9c1e", "acme", "opus", "42 tokens", "09.10.2026 10:00"]);
  });

  it("a short session id shows short; its tooltip and name carry the whole id", () => {
    const full = "1a2b3c4d-1d2e-4c3b-9a8f-1234567890ab";
    const { container } = render(<Provenance who="agent" kind="agent" session="s:1a2b3c4d" sessionFull={full} />);
    const chip = container.querySelector(".ah-session")!;
    expect(chip.textContent).toBe("1a2b3c4d");
    expect(chip.getAttribute("title")).toBe(`Session ${full}, idle. Click to copy the id`);
    expect(chip.getAttribute("aria-label")).toBe(`Session ${full}, idle. Click to copy the id`);
  });

  it("a long session id shows its source and first 8 characters; the whole id is on hover and a click copies it", async () => {
    const site = "site:355a1b2c-9d8e-4f00-8a1b-0123456789ab";
    const bare = "3c4d5e6f-0c3d-4e5f-9a8b-7c6d5e4f3a2b";
    const writeText = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
    render(
      <>
        <Provenance who="claude" kind="agent" session={site} />
        <Provenance who="claude" kind="agent" session={bare} />
      </>,
    );
    expect(screen.getByText("site · 355a1b2c")).toBeTruthy();
    expect(screen.getByText("3c4d5e6f")).toBeTruthy();
    expect(screen.queryByText(site)).toBeNull();
    expect(screen.queryByText(bare)).toBeNull();
    const chip = screen.getByRole("button", { name: `Session ${site}, idle. Click to copy the id` });
    expect(chip.getAttribute("title")).toBe(`Session ${site}, idle. Click to copy the id`);
    chip.focus();
    await userEvent.keyboard("{Enter}");
    expect(writeText).toHaveBeenCalledWith(site);
    expect(await screen.findByText("Copied to the clipboard")).toBeTruthy();
    expect(chip.textContent).toContain("Copied");
  });

  it("a refused copy says Not copied on the chip and to assistive tech", async () => {
    const site = "site:355a1b2c-9d8e-4f00-8a1b-0123456789ab";
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: vi.fn(() => Promise.reject(new Error("denied"))) } });
    render(<Provenance who="claude" kind="agent" session={site} />);
    const chip = screen.getByRole("button", { name: `Session ${site}, idle. Click to copy the id` });
    await userEvent.click(chip);
    expect(await screen.findByText("Not copied: the browser blocked the clipboard")).toBeTruthy();
    expect(chip.textContent).toContain("Not copied");
  });

  it("an owner has the user icon and no session; empty parts are left out", () => {
    const { container } = render(<Provenance who="owner" kind="owner" />);
    expect(container.querySelector(".ah-prov")!.children).toHaveLength(1);
    expect(container.querySelector(".ah-session")).toBeNull();
  });
});

describe("SessionChip", () => {
  it("names its state for assistive tech and is a button only with onClick", async () => {
    const onClick = vi.fn();
    const { rerender } = render(<SessionChip id="s:1" state="waiting" />);
    expect(screen.getByLabelText("Session s:1, waiting").tagName).toBe("SPAN");
    rerender(<SessionChip id="s:1" state="waiting" showState onClick={onClick} />);
    await userEvent.click(screen.getByRole("button", { name: "Session s:1, waiting" }));
    expect(onClick).toHaveBeenCalledOnce();
    expect(screen.getByText("waiting")).toBeTruthy();
  });
});

describe("Note", () => {
  it("shows the text as prose with the provenance under it, no edit controls", () => {
    const { container } = render(<Note text="Hello **there**" by={{ who: "owner", kind: "owner", at: "09.10.2026 10:00" }} />);
    expect(container.querySelector("article .ah-prose strong")!.textContent).toBe("there");
    expect(container.querySelector("article > .ah-prov")).not.toBeNull();
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("a question note carries the 'Question for you' chip above the text", () => {
    const { container } = render(<Note question text="Which one?" by={{ who: "agent", kind: "agent" }} />);
    expect(container.querySelector("article")!.firstElementChild!.textContent).toBe("Question for you");
  });
});

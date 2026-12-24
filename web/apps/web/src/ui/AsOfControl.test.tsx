// @vitest-environment jsdom
import { act, cleanup, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { AsOfControl, asOfFromSearch, showMoment } from "./AsOfControl";

/** Sets the whole moment as one input: typing it key by key took the test past its timeout under parallel load. */
async function enter(input: HTMLElement, moment: string) {
  await userEvent.clear(input);
  await userEvent.paste(moment);
}

const created = "2026-10-05T00:00:00Z";
const thenAt = "2026-10-08T14:20:00Z";
const newest = "2026-10-09T10:05:00Z";
const versions = [
  { seq: 30, at: newest, label: "owner" },
  { seq: 20, at: thenAt, label: "claude" },
  { seq: 10, at: created, label: "owner" },
];

type Props = Parameters<typeof AsOfControl>[0];
const onChange = vi.fn();
const view = (over: Partial<Props> = {}) => render(<AsOfControl at={null} versions={versions} createdAt={created} recordLabel="DEMO-142" onChange={onChange} {...over} />);
const open = async () => {
  await userEvent.click(screen.getByRole("button", { name: /^As of: / }));
  return screen.findByRole("menu");
};
const run = async (el: HTMLElement) => {
  await userEvent.click(el);
  await userEvent.click(el);
};

beforeEach(() => {
  onChange.mockReset();
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-10-09T10:30:00Z"));
});
afterEach(() => {
  vi.useRealTimers();
  cleanup();
});

describe("the as-of address helpers", () => {
  it("asOfFromSearch accepts an instant with its offset and nothing else", () => {
    expect(asOfFromSearch("asof=2026-10-03T14%3A20%3A00Z")).toBe("2026-10-03T14:20:00Z");
    expect(asOfFromSearch("asof=2026-10-03")).toBeNull();
    expect(asOfFromSearch("asof=2026-10-03T14:20:00")).toBeNull();
    expect(asOfFromSearch("")).toBeNull();
  });

  it("showMoment reads DD.MM.YYYY HH:mm, seconds only when asked", () => {
    expect(showMoment("2026-10-03T14:20:37Z")).toBe(formatDateTime(new Date("2026-10-03T14:20:37Z")));
    expect(showMoment("2026-10-03T14:20:37Z")).not.toMatch(/:\d\d:\d\d/);
    expect(showMoment("2026-10-03T14:20:37Z", true)).toMatch(/:37$/);
  });
});

describe("AsOfControl", () => {
  it("a preset before createdAt is disabled with Before <recordLabel> existed", async () => {
    view({ createdAt: "2026-10-08T00:00:00Z" });
    const menu = await open();
    const week = within(menu).getByRole("menuitem", { name: /A week ago/ });
    expect(week.getAttribute("aria-disabled")).toBe("true");
    expect(week.textContent).toContain("Before DEMO-142 existed");
    const hour = within(menu).getByRole("menuitem", { name: /1 h ago/ });
    expect(hour.getAttribute("aria-disabled")).toBeNull();
    expect(hour.textContent).toContain(formatDateTime(new Date("2026-10-09T09:30:00Z")));
    await run(week);
    expect(onChange).not.toHaveBeenCalled();
    await run(within(menu).getByRole("menuitem", { name: /1 h ago/ }));
    expect(onChange).toHaveBeenCalledExactlyOnceWith("2026-10-09T09:30:00.000Z");
  });

  it("Alt+H opens it: Date and time..., the presets, Now, then the versions", async () => {
    view({ createdAt: "2026-09-01T00:00:00Z" });
    await userEvent.keyboard("{Alt>}h{/Alt}");
    const menu = await screen.findByRole("menu");
    const names = within(menu)
      .getAllByRole("menuitem")
      .map((i) => i.textContent.replace(/\d\d\.\d\d\.\d{4} \d\d:\d\d(:\d\d)?/g, "<t>"));
    expect(names).toEqual(["Date and time...", "1 h ago<t>", "Yesterday<t>", "A week ago<t>", "Now", "<t>owner", "<t>claude", "<t>owner"]);
  });

  it("Alt+H is ignored inside a dialog and a field, and when the control is not active", async () => {
    const { rerender } = render(
      <>
        <AsOfControl at={null} versions={versions} createdAt={created} recordLabel="DEMO-142" onChange={onChange} />
        <div role="dialog" aria-label="Add link">
          <button type="button">Inside</button>
        </div>
        <input aria-label="Field" />
      </>,
    );
    screen.getByRole("button", { name: "Inside" }).focus();
    await userEvent.keyboard("{Alt>}h{/Alt}");
    screen.getByRole("textbox", { name: "Field" }).focus();
    await userEvent.keyboard("{Alt>}h{/Alt}");
    expect(screen.queryByRole("menu")).toBeNull();
    rerender(
      <>
        <AsOfControl at={null} versions={versions} createdAt={created} recordLabel="DEMO-142" onChange={onChange} active={false} />
      </>,
    );
    document.body.focus();
    await userEvent.keyboard("{Alt>}h{/Alt}");
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("Alt+H pressed on a focused item of the open menu is not taken", async () => {
    view();
    const menu = await open();
    const item = within(menu).getAllByRole("menuitem")[0]!;
    item.focus();
    const ev = new KeyboardEvent("keydown", { key: "h", altKey: true, bubbles: true, cancelable: true });
    act(() => void item.dispatchEvent(ev));
    expect(ev.defaultPrevented).toBe(false);
    expect(screen.getAllByRole("menu")).toHaveLength(1);
  });

  it("Alt+H opens it by the physical key in a Cyrillic layout (the key types р)", async () => {
    view();
    const ev = new KeyboardEvent("keydown", { key: "р", code: "KeyH", altKey: true, bubbles: true, cancelable: true });
    act(() => void window.dispatchEvent(ev));
    expect(ev.defaultPrevented).toBe(true);
    expect(await screen.findByRole("menu")).toBeTruthy();
  });

  it("the key of a chord with Ctrl or Shift is left alone", () => {
    view();
    const ev = new KeyboardEvent("keydown", { key: "h", altKey: true, ctrlKey: true, bubbles: true, cancelable: true });
    act(() => void window.dispatchEvent(ev));
    expect(ev.defaultPrevented).toBe(false);
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("the face reads As of: now, or the moment as DD.MM.YYYY HH:mm", () => {
    view();
    expect(screen.getByRole("button", { name: "As of: now" })).toBeTruthy();
    cleanup();
    view({ at: thenAt });
    expect(screen.getByRole("button", { name: `As of: ${formatDateTime(new Date(thenAt))}` })).toBeTruthy();
  });

  it("the version menu adds seconds only where two versions share a minute", async () => {
    view({
      versions: [
        { seq: 31, at: "2026-10-09T10:05:40Z", label: "claude" },
        { seq: 30, at: "2026-10-09T10:05:10Z", label: "owner" },
        { seq: 20, at: thenAt, label: "claude" },
      ],
    });
    const menu = await open();
    const rows = within(menu)
      .getAllByRole("menuitem")
      .slice(-3)
      .map((i) => i.textContent);
    expect(rows[0]).toContain(formatDateTime(new Date("2026-10-09T10:05:40Z"), true));
    expect(rows[1]).toContain(formatDateTime(new Date("2026-10-09T10:05:10Z"), true));
    expect(rows[2]).toContain(formatDateTime(new Date(thenAt)));
    expect(rows[2]).not.toMatch(/\d\d:\d\d:\d\d/);
  });

  it("a version, Now and the arrows report the moment through onChange", async () => {
    view({ at: thenAt });
    await userEvent.click(screen.getByRole("button", { name: "Previous version" }));
    expect(onChange).toHaveBeenLastCalledWith(created);
    await userEvent.click(screen.getByRole("button", { name: "Next version" }));
    expect(onChange).toHaveBeenLastCalledWith(newest);
    const menu = await open();
    await run(within(menu).getByRole("menuitem", { name: "Now" }));
    expect(onChange).toHaveBeenLastCalledWith(null);
  });

  it("from the newest version Next goes back to now; at now there is no next", async () => {
    view({ at: newest });
    await userEvent.click(screen.getByRole("button", { name: "Next version" }));
    expect(onChange).toHaveBeenLastCalledWith(null);
    cleanup();
    view();
    expect(screen.getByRole("button", { name: "Next version" }).hasAttribute("disabled")).toBe(true);
  });

  it("a typed DD.MM.YYYY HH:mm is reported; a wrong one, one before createdAt and one in the future cannot be shown", async () => {
    view();
    const menu = await open();
    await run(within(menu).getByRole("menuitem", { name: "Date and time..." }));
    const dialog = await screen.findByRole("dialog");
    const input = within(dialog).getByLabelText("Date and time");
    const show = within(dialog).getByRole("button", { name: "Show" });
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "31.02.2026 10:00");
    expect(within(dialog).getByText("Type a date and time as DD.MM.YYYY HH:mm.")).toBeTruthy();
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "30.09.2026 10:00");
    expect(within(dialog).getByText("Before DEMO-142 existed")).toBeTruthy();
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "01.01.2030 10:00");
    expect(within(dialog).getByText("Pick a moment that has already passed.")).toBeTruthy();
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "08.10.2026 14:20");
    expect(show.hasAttribute("disabled")).toBe(false);
    await userEvent.click(show);
    expect(onChange).toHaveBeenCalledExactlyOnceWith(new Date(2026, 9, 8, 14, 20).toISOString());
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("Previous says why it stops when older versions are not loaded; at the true first version it is plain", () => {
    view({ at: created, olderNotLoaded: true });
    const prev = screen.getByRole("button", { name: "Previous version: older ones are in History" });
    expect(prev.hasAttribute("disabled")).toBe(true);
    cleanup();
    view({ at: created });
    expect(screen.getByRole("button", { name: "Previous version" }).hasAttribute("disabled")).toBe(true);
  });

  it("two versions at one instant are one row", async () => {
    view({ versions: [...versions, { seq: 11, at: created, label: "claude" }] });
    const menu = await open();
    expect(within(menu).getAllByRole("menuitem")).toHaveLength(8);
  });
});

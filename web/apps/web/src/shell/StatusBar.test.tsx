// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { StatusBar } from "./StatusBar";
import type { HubStatus } from "./ShellData";

const now = new Date(2026, 9, 9, 16, 0);
const status = (over: Partial<{ at: string | null; ok: boolean; error: string | null; waiting: number; rejected: number }> = {}): HubStatus => ({
  version: "1.0.0",
  backup: { lastVerifiedAt: over.at === undefined ? new Date(2026, 9, 9, 3, 0).toISOString() : over.at, ok: over.ok ?? true, error: over.error ?? null },
  queue: { waiting: over.waiting ?? 0, rejected: over.rejected ?? 0 },
  workers: [{ name: "indexer", awake: false }],
  eco: null,
});

const items = (c: HTMLElement) => [...c.querySelectorAll(".ah-statusbar__item")].map((e) => e.textContent);

describe("StatusBar", () => {
  it("quiet when healthy: only the verified backup, on the left with its check mark; an asleep worker is not announced", () => {
    const { container } = render(<StatusBar status={status()} reachable now={now} />);
    expect(items(container)).toEqual(["Backup 09.10.2026 03:00, verified"]);
    expect(container.querySelector(".ah-statusbar__group--right")!.textContent).toBe("");
    const backup = container.querySelector('.ah-statusbar__group button[data-status="backup"]')!;
    expect(backup.textContent).toBe("Backup 09.10.2026 03:00, verified");
    expect(backup.querySelector("svg")).not.toBeNull();
  });

  it("a problem is an item of its own with a tone, an icon and words", () => {
    const { container } = render(<StatusBar status={status({ waiting: 3, rejected: 1 })} reachable={false} now={now} />);
    expect(items(container)).toEqual(["Disconnected", "3 writes queued", "1 write rejected", "Backup 09.10.2026 03:00, verified"]);
    expect(container.querySelector('[data-status="queued"]')!.className).toContain("ah-statusbar__item--info");
    expect(container.querySelector('[data-status="disconnected"] svg')).not.toBeNull();
  });

  it("a backup older than a day, or a failed one, is overdue; none at all says so", () => {
    const old = render(<StatusBar status={status({ at: new Date(2026, 9, 8, 15, 0).toISOString() })} reachable now={now} />);
    expect(items(old.container)).toEqual(["Backup overdue"]);
    old.unmount();
    const failed = render(<StatusBar status={status({ ok: false, error: "copy not verified" })} reachable now={now} />);
    expect(screen.getByText("Backup overdue").getAttribute("title")).toBe("copy not verified");
    failed.unmount();
    render(<StatusBar status={status({ at: null, ok: false, error: "backups are off" })} reachable now={now} />);
    expect(screen.getByText("No verified backup")).toBeTruthy();
  });
});

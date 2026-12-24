// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { formatGraphUrl, parseGraphUrl, type GraphUrl } from "@agentshub/core/graph/url";
import { walkF, walkImpact } from "@agentshub/core/graph/testing/walks";
import type { WalkData } from "@agentshub/core/graph/view";
import { GraphExplorer } from "./GraphExplorer";

const plate = (text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0);

function setup(start: string, walkFor: (u: GraphUrl) => WalkData = (u) => ({ ...walkF(u.depth), focus: u.focus ?? "task:F" })) {
  const calls: { url: string; push: boolean }[] = [];
  const onRefresh = vi.fn();
  function Harness() {
    const [url, setUrl] = useState(() => parseGraphUrl(start));
    return (
      <GraphExplorer
        url={url}
        walk={walkFor(url)}
        loading={false}
        error={null}
        measure={plate}
        viewport={{ width: 1600, height: 900 }}
        onUrl={(next, push) => {
          calls.push({ url: formatGraphUrl(next), push: !!push });
          setUrl(parseGraphUrl(formatGraphUrl(next)));
        }}
        onRefresh={onRefresh}
        changed={0}
      />
    );
  }
  const utils = render(<Harness />);
  const last = () => parseGraphUrl(calls[calls.length - 1]?.url ?? start);
  const key = (k: string, o: Partial<KeyboardEventInit> = {}) => fireEvent.keyDown(document.body, { key: k, ...o });
  return { ...utils, calls, last, key, onRefresh };
}

beforeEach(() => {
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});

describe("GraphToolbar", () => {
  it("1/2/3 and +/- change depth; impact allows 4", () => {
    const n = setup("?focus=task:F");
    n.key("2");
    expect(n.last().depth).toBe(2);
    n.key("3");
    expect(n.last().depth).toBe(3);
    n.key("4");
    expect(n.last().depth).toBe(3);
    n.key("+");
    expect(n.last().depth).toBe(3);
    n.key("-");
    expect(n.last().depth).toBe(2);
    n.key("1");
    n.key("-");
    expect(n.last().depth).toBe(1);
    n.key("+");
    expect(n.last().depth).toBe(2);
    expect(n.container.querySelector('[data-seg="2"]')?.getAttribute("aria-checked")).toBe("true");
    expect(n.container.querySelector('[data-seg="4"]')).toBeNull();
    n.unmount();

    const i = setup("?focus=task:F&mode=i", () => walkImpact());
    expect(i.container.querySelector('[data-seg="4"]')).not.toBeNull();
    i.key("4");
    expect(i.last().depth).toBe(4);
    i.key("+");
    expect(i.last().depth).toBe(4);
    i.key("-");
    expect(i.last().depth).toBe(3);
    expect(i.calls.every((c) => !c.push)).toBe(true);
  });

  it("Backspace walks the focus history", async () => {
    const s = setup("?focus=task:F&depth=2");
    const user = userEvent.setup();
    const node = (id: string) => s.container.querySelector<HTMLElement>(`.ah-diagram [data-node="${CSS.escape(id)}"]`)!;
    await user.click(node("card:A"));
    await user.keyboard("{Enter}");
    expect(s.last().focus).toBe("card:A");
    await user.click(node("file:H"));
    await user.keyboard("{Enter}");
    expect(s.last().focus).toBe("file:H");
    s.key("Backspace");
    expect(s.last().focus).toBe("card:A");
    s.key("Backspace");
    expect(s.last().focus).toBe("task:F");
    const before = s.calls.length;
    expect(s.key("Backspace")).toBe(true);
    expect(s.calls).toHaveLength(before);
    expect(s.getByRole("button", { name: "Back to the previous focus" })).toHaveProperty("disabled", true);
  });

  it("the keys still work after a filter checkbox was clicked", () => {
    const s = setup("?focus=task:F");
    const box = s.container.querySelector<HTMLInputElement>('input[data-node-type="fact"]')!;
    fireEvent.click(box);
    box.focus();
    expect(document.activeElement).toBe(box);
    fireEvent.keyDown(box, { key: "2" });
    expect(s.last().depth).toBe(2);
    fireEvent.keyDown(box, { key: "+" });
    expect(s.last().depth).toBe(3);
    fireEvent.keyDown(box, { key: "r" });
    expect(s.onRefresh).toHaveBeenCalledTimes(1);
    const text = document.createElement("input");
    document.body.append(text);
    fireEvent.keyDown(text, { key: "1" });
    expect(s.last().depth).toBe(3);
    text.remove();
  });

  it("Ctrl + + / - / 0 are not handled (default not prevented)", () => {
    const s = setup("?focus=task:F&depth=2");
    for (const k of ["+", "-", "=", "0"]) {
      expect(s.key(k, { ctrlKey: true }), k).toBe(true);
    }
    expect(s.calls).toEqual([]);
    expect(s.onRefresh).not.toHaveBeenCalled();
  });

  it('the Freshness chip counts stale facts; on, they get tone warning and "check"', () => {
    const s = setup("?focus=task:F&depth=2");
    // At depth 2 B, C and S are stale (U is reached by no edge, G is retired).
    const chip = s.getByRole("button", { name: /Freshness/ });
    expect(chip.textContent).toBe("Freshness");
    expect(chip.getAttribute("aria-pressed")).toBe("false");
    const el = (id: string) => s.container.querySelector<HTMLElement>(`.ah-diagram [data-node="${CSS.escape(id)}"]`)!;
    expect(el("fact:B").className).not.toContain("ah-node--warning");
    expect(el("fact:B").textContent).not.toContain("check");
    fireEvent.click(chip);
    expect(s.last().freshness).toBe(true);
    expect(s.getByRole("button", { name: /Freshness/ }).getAttribute("aria-pressed")).toBe("true");
    expect(s.getByRole("button", { name: /Freshness/ }).textContent).toBe("Freshness: 3 stale");
    for (const id of ["fact:B", "fact:C", "fact:S"]) {
      expect(el(id).className, id).toContain("ah-node--warning");
      expect(el(id).textContent, id).toContain("check");
    }
    expect(el("card:A").className).not.toContain("ah-node--warning");
    expect(el("fact:G").className).toContain("ah-node--dimmed");
  });
});

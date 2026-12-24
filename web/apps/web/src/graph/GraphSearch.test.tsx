// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fakeHub } from "../tasks/fakeHub";
import { GraphSearch } from "./GraphSearch";

beforeEach(() => vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] }));
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

function gnode(ref: string, o: Record<string, unknown> = {}) {
  const i = ref.indexOf(":");
  return { id: `gn:${ref}`, ref, kind: ref.slice(0, i), key: ref.slice(i + 1), label: ref.slice(i + 1), work: false, unresolved: false, task: null, ...o };
}
const answer = (refs: string[], capped = false) => ({ data: { graphSearch: { capped, nodes: refs.map((r) => gnode(r)) } } });

function mount(handler: (v: Record<string, unknown>) => unknown) {
  const hub = fakeHub({ GraphSearchQuery: handler });
  const onPick = vi.fn();
  const onEscape = vi.fn();
  const utils = render(
    <hub.wrapper>
      <GraphSearch scope={{ project: null, org: null }} onPick={onPick} onEscape={onEscape} />
    </hub.wrapper>,
  );
  const box = screen.getByRole<HTMLInputElement>("searchbox", { name: "Find a node" });
  const type = (text: string) => fireEvent.change(box, { target: { value: text } });
  const settle = async () => {
    for (let i = 0; i < 20; i++) await act(() => vi.advanceTimersByTimeAsync(10));
  };
  return { ...utils, hub, onPick, onEscape, box, type, settle };
}

describe("GraphSearch", () => {
  it("asks once, 150 ms after the last keystroke, for the trimmed text", async () => {
    const s = mount(() => answer([]));
    s.type("a");
    await act(() => vi.advanceTimersByTimeAsync(100));
    s.type("ab");
    await act(() => vi.advanceTimersByTimeAsync(100));
    s.type(" abc ");
    await act(() => vi.advanceTimersByTimeAsync(149));
    expect(s.hub.named("GraphSearchQuery")).toHaveLength(0);
    await act(() => vi.advanceTimersByTimeAsync(1));
    expect(s.hub.named("GraphSearchQuery")).toHaveLength(1);
    expect(s.hub.named("GraphSearchQuery")[0]!.variables).toEqual({ text: "abc", scope: null });
  });

  it("sends the scope it was given", async () => {
    const hub = fakeHub({ GraphSearchQuery: () => answer([]) });
    render(
      <hub.wrapper>
        <GraphSearch scope={{ project: "DEMO", org: null }} onPick={() => undefined} onEscape={() => undefined} />
      </hub.wrapper>,
    );
    fireEvent.change(screen.getByRole("searchbox"), { target: { value: "x" } });
    await act(() => vi.advanceTimersByTimeAsync(200));
    expect(hub.named("GraphSearchQuery")[0]!.variables).toEqual({ text: "x", scope: { project: "DEMO", org: null } });
  });

  it("two results of one name show their folder dimmed after it; a name met once shows none", async () => {
    const twin = (ref: string) => gnode(ref, { label: "SKILL.md" });
    const s = mount(() => ({ data: { graphSearch: { capped: false, nodes: [twin("doc:/skills/wrap/SKILL.md"), twin("doc:/skills/fan-out/SKILL.md"), gnode("doc:/a/one.md", { label: "one.md" })] } } }));
    s.type("md");
    await s.settle();
    const rows = within(screen.getByRole("region", { name: "doc, 3" })).getAllByRole("button");
    expect(rows.map((r) => r.querySelector("[data-dir]")?.textContent ?? null)).toEqual(["wrap", "fan-out", null]);
  });
  it("lists the results grouped by type with counts", async () => {
    const s = mount(() => answer(["doc:a", "task:T-1", "doc:b", "doc:c"]));
    s.type("a");
    await s.settle();
    const docs = screen.getByRole("region", { name: "doc, 3" });
    expect(within(docs).getAllByRole("button")).toHaveLength(3);
    expect(within(screen.getByRole("region", { name: "task, 1" })).getAllByRole("button")).toHaveLength(1);
    expect(screen.getAllByRole("region").map((r) => r.getAttribute("aria-label"))).toEqual(["doc, 3", "task, 1"]);
  });

  it("a result row shows the node's name, never its raw path; the ref is the row's tooltip", async () => {
    const path = "C:/Users/x/.claude/projects/p/memory/router-term.md";
    const s = mount(() => ({
      data: { graphSearch: { capped: false, nodes: [gnode(`card:${path}`, { label: "router-term" }), gnode("task:DEMO-7", { task: { code: "DEMO-7", title: "Fix it", status: "open", project: "DEMO", colourSlot: 1 } })] } },
    }));
    s.type("r");
    await s.settle();
    const [card, task] = screen.getAllByRole("button");
    expect(card!.textContent).toBe("router-term");
    expect(card!.getAttribute("title")).toBe(`card:${path}`);
    expect(task!.textContent).toBe("Fix itDEMO-7");
  });

  it("Enter focuses the first result", async () => {
    const s = mount(() => answer(["doc:first", "task:T-1", "doc:third"]));
    s.type("f");
    await s.settle();
    fireEvent.keyDown(s.box, { key: "Enter" });
    expect(s.onPick).toHaveBeenCalledTimes(1);
    expect(s.onPick).toHaveBeenCalledWith("doc:first");
  });

  it("Enter before the answer waits for it and focuses the first result of the current text", async () => {
    const s = mount((v) => answer(v.text === "old" ? ["doc:old"] : ["doc:new1", "doc:new2"]));
    s.type("old");
    await s.settle();
    s.type("new");
    fireEvent.keyDown(s.box, { key: "Enter" });
    expect(s.onPick).not.toHaveBeenCalled();
    await s.settle();
    expect(s.onPick).toHaveBeenCalledTimes(1);
    expect(s.onPick).toHaveBeenCalledWith("doc:new1");
  });

  it("a click on a result focuses it", async () => {
    const s = mount(() => answer(["doc:a", "doc:b"]));
    s.type("a");
    await s.settle();
    fireEvent.click(screen.getByTitle("doc:b"));
    expect(s.onPick).toHaveBeenCalledWith("doc:b");
  });

  it("a capped answer says first 50 matches", async () => {
    const s = mount(() =>
      answer(
        Array.from({ length: 50 }, (_, i) => `doc:d${i}`),
        true,
      ),
    );
    s.type("d");
    await s.settle();
    expect(screen.getByText("first 50 matches")).toBeTruthy();
  });

  it("an uncapped answer does not say it", async () => {
    const s = mount(() => answer(["doc:d1"]));
    s.type("d");
    await s.settle();
    expect(screen.queryByText("first 50 matches")).toBeNull();
  });

  it("an empty result says what the search looks at", async () => {
    const s = mount(() => answer([]));
    s.type("zzz");
    await s.settle();
    expect(screen.getByText('Nothing matches "zzz". The search matches the end of a node\'s key or its whole label.')).toBeTruthy();
  });

  it("a failed read is an error, not an empty result", async () => {
    const s = mount(() => ({ errors: [{ message: "the hub is down" }] }));
    s.type("a");
    await s.settle();
    expect(screen.getByText(/The search could not be read: the hub is down/)).toBeTruthy();
    expect(screen.queryByText(/Nothing matches/)).toBeNull();
  });

  it("Esc returns to the canvas", async () => {
    const s = mount(() => answer(["doc:a"]));
    s.type("a");
    await s.settle();
    fireEvent.keyDown(s.box, { key: "Escape" });
    expect(s.onEscape).toHaveBeenCalledTimes(1);
    expect(s.onPick).not.toHaveBeenCalled();
  });

  it("a letter, digit or Backspace on a focused result never reaches the explorer's shortcuts; a chord still does", async () => {
    const s = mount(() => answer(["doc:a", "doc:b"]));
    s.type("a");
    await s.settle();
    const row = screen.getByTitle("doc:b");
    row.focus();
    const heard: string[] = [];
    const on = (e: KeyboardEvent) => heard.push(`${e.ctrlKey ? "C" : ""}${e.key}`);
    window.addEventListener("keydown", on);
    for (const key of ["r", "2", "+", "Backspace"]) fireEvent.keyDown(row, { key });
    fireEvent.keyDown(row, { key: "k", ctrlKey: true });
    window.removeEventListener("keydown", on);
    expect(heard).toEqual(["Ck"]);
  });

  it("chords typed in the search box still reach the global shortcuts (Ctrl+K, Alt+1, the theme chord)", () => {
    const s = mount(() => answer(["doc:a"]));
    const heard: string[] = [];
    const on = (e: KeyboardEvent) => heard.push(`${e.ctrlKey ? "C" : ""}${e.altKey ? "A" : ""}${e.shiftKey ? "S" : ""}${e.key}`);
    window.addEventListener("keydown", on);
    fireEvent.keyDown(s.box, { key: "k", ctrlKey: true });
    fireEvent.keyDown(s.box, { key: "1", altKey: true });
    fireEvent.keyDown(s.box, { key: "T", ctrlKey: true, shiftKey: true });
    window.removeEventListener("keydown", on);
    expect(heard).toEqual(["Ck", "A1", "CST"]);
  });

  it("an Enter pressed before the answer is dropped when the text changes meanwhile", async () => {
    const s = mount((v) => answer(v.text === "a" ? ["doc:a1"] : ["doc:b1"]));
    s.type("a");
    fireEvent.keyDown(s.box, { key: "Enter" });
    s.type("ab");
    await s.settle();
    expect(s.onPick).not.toHaveBeenCalled();
  });

  it("an Enter pressed before the answer is dropped when the box loses focus", async () => {
    const s = mount(() => answer(["doc:a1"]));
    s.box.focus();
    s.type("a");
    fireEvent.keyDown(s.box, { key: "Enter" });
    fireEvent.blur(s.box);
    await s.settle();
    expect(s.onPick).not.toHaveBeenCalled();
  });

  it("an old error is gone as soon as a new search starts", async () => {
    const s = mount((v) => (v.text === "bad" ? { errors: [{ message: "the hub is down" }] } : answer(["doc:a"])));
    s.type("bad");
    await s.settle();
    expect(screen.getByText(/The search could not be read: the hub is down/)).toBeTruthy();
    s.type("good");
    expect(screen.queryByText(/The search could not be read/)).toBeNull();
  });

  it("clearing the text drops the results and asks nothing", async () => {
    const s = mount(() => answer(["doc:a"]));
    s.type("a");
    await s.settle();
    expect(screen.getAllByRole("region")).toHaveLength(1);
    s.type("  ");
    await s.settle();
    expect(screen.queryAllByRole("region")).toHaveLength(0);
    expect(s.hub.named("GraphSearchQuery")).toHaveLength(1);
  });
});

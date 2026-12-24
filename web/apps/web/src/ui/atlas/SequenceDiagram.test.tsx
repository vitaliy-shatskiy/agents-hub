// @vitest-environment jsdom
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { SequenceDiagram, type SequenceActor, type SequenceMessage } from "./SequenceDiagram";

const actors: SequenceActor[] = [
  { id: "web", label: "Web UI", icon: "services", category: 1 },
  { id: "disp", label: "Dispatcher", subtitle: "hub", category: 2 },
  { id: "pipe", label: "Pipe", category: 3, state: "planned" },
];

const step = (id: string, from: string, to: string, label: string, extra: Partial<SequenceMessage> = {}): SequenceMessage => ({ id, from, to, label, ...extra });

const steps: SequenceMessage[] = [step("a", "web", "disp", "create task"), step("b", "disp", "web", "task created", { kind: "reply" }), step("c", "disp", "pipe", "send", { state: "planned" })];

const msg = (c: HTMLElement, id: string) => c.querySelector<HTMLElement>(`[data-step="${id}"]`)!;

describe("SequenceDiagram", () => {
  it("is a group named by its label; actors sit in equal columns of at least 144 px", () => {
    const { container } = render(<SequenceDiagram label="Create a task" actors={actors} messages={steps} />);
    const group = screen.getByRole("group", { name: "Create a task" });
    expect(group.className).toContain("ah-seq");
    expect(group.style.gridTemplateColumns).toBe("repeat(3, minmax(144px, 1fr))");
    const cols = [...container.querySelectorAll<HTMLElement>(".ah-seq__actor")];
    expect(cols.map((a) => a.textContent)).toEqual(["Web UI", "Dispatcher" + "hub", "Pipe" + "planned"]);
    expect(cols.map((a) => a.style.gridColumn)).toEqual(["1", "2", "3"]);
  });

  it("names itself 'Sequence diagram' without a label", () => {
    render(<SequenceDiagram actors={actors} messages={steps} />);
    expect(screen.getByRole("group", { name: "Sequence diagram" })).toBeTruthy();
  });

  it("draws every actor it is given (the six-actor rule is the screen's), one column each", () => {
    const many = Array.from({ length: 8 }, (_, i) => ({ id: `x${i}`, label: `Actor ${i}` }));
    const { container } = render(<SequenceDiagram actors={many} messages={[step("m1", "x0", "x7", "far")]} />);
    expect(container.querySelectorAll(".ah-seq__actor")).toHaveLength(8);
    expect(container.querySelectorAll(".ah-seq__lifeline")).toHaveLength(8);
    expect((container.querySelector(".ah-seq") as HTMLElement).style.gridTemplateColumns).toBe("repeat(8, minmax(144px, 1fr))");
    expect(msg(container, "m1").style.gridColumn).toBe("1 / 9");
  });

  it("a step that names an unknown actor still counts and is numbered; its row stays empty", () => {
    const { container } = render(<SequenceDiagram actors={actors} limit={2} messages={[step("a", "web", "disp", "first"), step("x", "web", "ghost", "lost"), step("c", "disp", "web", "third")]} />);
    // With limit 2 the third step is cut and the cap says 2 of 3.
    expect([...container.querySelectorAll(".ah-edge-label")].map((l) => l.textContent)).toEqual(["1. first"]);
    expect(container.querySelector(".ah-seq__more")!.textContent).toBe("showing 2 of 3 steps");
    const all = render(<SequenceDiagram actors={actors} messages={[step("x", "web", "ghost", "lost"), step("c", "disp", "web", "third")]} />);
    expect([...all.container.querySelectorAll(".ah-edge-label")].map((l) => l.textContent)).toEqual(["2. third"]);
  });

  it("numbers the messages through the sections; a section is a heading with its note", () => {
    const { container } = render(
      <SequenceDiagram
        actors={actors}
        messages={[{ section: "Send over the pipe", note: "2 steps" }, step("a", "web", "disp", "create task"), step("b", "disp", "pipe", "send"), { section: "Reply" }, step("c", "pipe", "web", "done", { kind: "reply" })]}
      />,
    );
    expect([...container.querySelectorAll(".ah-edge-label")].map((l) => l.textContent)).toEqual(["1. create task", "2. send", "3. done"]);
    const heads = screen.getAllByRole("heading");
    expect(heads.map((h) => h.textContent)).toEqual(["Send over the pipe2 steps", "Reply"]);
    expect(heads[0]!.querySelector(".ah-seq__section-note")!.textContent).toBe("2 steps");
    expect(heads[0]!.style.gridColumn).toBe("1 / -1");
  });

  it("a call has a filled head, a reply an open one; direction comes from from and to", () => {
    const { container } = render(<SequenceDiagram actors={actors} messages={steps} />);
    expect(msg(container, "a").className).not.toContain("ah-seq__msg--reply");
    expect(msg(container, "a").className).not.toContain("ah-seq__msg--left");
    expect(msg(container, "a").querySelector(".ah-seq__line > .ah-seq__head")).toBeTruthy();
    expect(msg(container, "b").className).toContain("ah-seq__msg--reply");
    expect(msg(container, "b").className).toContain("ah-seq__msg--left");
    expect(msg(container, "b").style.gridColumn).toBe("1 / 3");
    expect(msg(container, "a").style.gridColumn).toBe("1 / 3");
  });

  it("a planned step is dashed; a planned actor has a dashed lifeline and the planned tag", () => {
    const { container } = render(<SequenceDiagram actors={actors} messages={steps} />);
    expect(msg(container, "c").className).toContain("ah-seq__msg--planned");
    expect(msg(container, "a").className).not.toContain("ah-seq__msg--planned");
    const lifelines = [...container.querySelectorAll(".ah-seq__lifeline")].map((l) => l.className.includes("ah-seq__lifeline--planned"));
    expect(lifelines).toEqual([false, false, true]);
    expect(container.querySelectorAll(".ah-seq__actor .ah-tag")).toHaveLength(1);
  });

  it("a planned actor drops its tag with tag false", () => {
    const { container } = render(<SequenceDiagram actors={[{ id: "p", label: "P", state: "planned", tag: false }]} messages={[]} />);
    expect(container.querySelector(".ah-tag")).toBeNull();
    expect(container.querySelector(".ah-seq__lifeline--planned")).toBeTruthy();
  });

  it("a self-step is a loop on the right of its lifeline with no straight line", () => {
    const { container } = render(<SequenceDiagram actors={actors} messages={[step("s", "disp", "disp", "validate")]} />);
    const m = msg(container, "s");
    expect(m.className).toContain("ah-seq__msg--self");
    expect(m.querySelector(".ah-seq__self")).toBeTruthy();
    expect(m.querySelector(".ah-seq__line")).toBeNull();
    expect(m.style.gridColumn).toBe("2 / -1");
    expect(m.style.getPropertyValue("--ah-span")).toBe("2");
  });

  it("a step between two actors spans the columns between them", () => {
    const { container } = render(<SequenceDiagram actors={actors} messages={[step("w", "pipe", "web", "far")]} />);
    expect(msg(container, "w").style.gridColumn).toBe("1 / 4");
    expect(msg(container, "w").style.getPropertyValue("--ah-span")).toBe("3");
  });

  describe("the cap", () => {
    const long: SequenceMessage[] = Array.from({ length: 64 }, (_, i) => step(`m${i}`, i % 2 ? "disp" : "web", i % 2 ? "web" : "disp", `step ${i}`));

    it("shows 'showing 20 of 64 steps' with 'Show 20 more', which calls onMore", async () => {
      const onMore = vi.fn();
      const { container } = render(<SequenceDiagram actors={actors} messages={long} limit={20} onMore={onMore} />);
      expect(container.querySelectorAll(".ah-seq__msg")).toHaveLength(20);
      const more = container.querySelector<HTMLElement>(".ah-seq__more")!;
      expect(within(more).getByText("showing 20 of 64 steps")).toBeTruthy();
      await userEvent.click(within(more).getByRole("button", { name: "Show 20 more" }));
      expect(onMore).toHaveBeenCalledTimes(1);
    });

    it("'Show N more' uses step, and at most what is left", () => {
      const a = render(<SequenceDiagram actors={actors} messages={long} limit={20} step={10} onMore={() => {}} />);
      expect(a.getByRole("button", { name: "Show 10 more" })).toBeTruthy();
      a.unmount();
      const b = render(<SequenceDiagram actors={actors} messages={long} limit={60} onMore={() => {}} />);
      expect(b.getByRole("button", { name: "Show 4 more" })).toBeTruthy();
    });

    it("without onMore the cap is said and no button is offered", () => {
      const { container } = render(<SequenceDiagram actors={actors} messages={long} limit={20} />);
      expect(container.querySelector(".ah-seq__more")!.textContent).toBe("showing 20 of 64 steps");
      expect(screen.queryByRole("button")).toBeNull();
    });

    it("says nothing when every step is drawn", () => {
      const { container } = render(<SequenceDiagram actors={actors} messages={steps} limit={20} onMore={() => {}} />);
      expect(container.querySelector(".ah-seq__more")).toBeNull();
    });

    it("a section title comes only with its first step: the cap never ends on a title, also exactly on a section border", () => {
      const msgs = [{ section: "One" }, step("a", "web", "disp", "a"), step("b", "web", "disp", "b"), { section: "Two" }, step("c", "web", "disp", "c")];
      const exact = render(<SequenceDiagram actors={actors} messages={msgs} limit={2} />);
      expect(exact.getAllByRole("heading").map((h) => h.textContent)).toEqual(["One"]);
      expect(exact.container.querySelectorAll(".ah-seq__msg")).toHaveLength(2);
      exact.unmount();
      const over = render(<SequenceDiagram actors={actors} messages={msgs} limit={3} />);
      expect(over.getAllByRole("heading").map((h) => h.textContent)).toEqual(["One", "Two"]);
    });
  });

  describe("selection", () => {
    it("selectedId marks that step and dims the others", () => {
      const { container } = render(<SequenceDiagram actors={actors} messages={steps} selectedId="b" />);
      expect(msg(container, "b").className).toContain("ah-seq__msg--selected");
      expect(msg(container, "b").className).not.toContain("ah-seq__msg--dimmed");
      for (const id of ["a", "c"]) {
        expect(msg(container, id).className).toContain("ah-seq__msg--dimmed");
        expect(msg(container, id).className).not.toContain("ah-seq__msg--selected");
      }
    });

    it("steps without ids are picked, shown selected and dimmed by their number", async () => {
      const bare: SequenceMessage[] = [
        { from: "web", to: "disp", label: "a" },
        { from: "disp", to: "web", label: "b" },
        { from: "web", to: "disp", label: "c" },
      ];
      const onSelect = vi.fn();
      const { container } = render(<SequenceDiagram actors={actors} messages={bare} selectedId="2" onSelect={onSelect} />);
      expect(msg(container, "2").className).toContain("ah-seq__msg--selected");
      expect(msg(container, "1").className).toContain("ah-seq__msg--dimmed");
      expect(msg(container, "3").className).toContain("ah-seq__msg--dimmed");
      await userEvent.click(msg(container, "3"));
      expect(onSelect).toHaveBeenLastCalledWith("3");
    });

    it("dimOthers false keeps the others lit; with no selection nothing is dimmed", () => {
      const a = render(<SequenceDiagram actors={actors} messages={steps} selectedId="b" dimOthers={false} />);
      expect(a.container.querySelectorAll(".ah-seq__msg--dimmed")).toHaveLength(0);
      a.unmount();
      const b = render(<SequenceDiagram actors={actors} messages={steps} />);
      expect(b.container.querySelectorAll(".ah-seq__msg--dimmed, .ah-seq__msg--selected")).toHaveLength(0);
    });

    it("a message's own selected and dimmed flags are drawn", () => {
      const { container } = render(<SequenceDiagram actors={actors} messages={[step("a", "web", "disp", "x", { selected: true }), step("b", "web", "disp", "y", { dimmed: true })]} />);
      expect(msg(container, "a").className).toContain("ah-seq__msg--selected");
      expect(msg(container, "b").className).toContain("ah-seq__msg--dimmed");
    });
  });

  describe("access", () => {
    it("every row is named 'N. From to To: label'; a self-step, a reply and a planned step say so", () => {
      render(
        <SequenceDiagram
          actors={actors}
          messages={[step("a", "web", "disp", "create task"), step("b", "disp", "disp", "validate"), step("c", "disp", "web", "ok", { kind: "reply" }), step("d", "disp", "pipe", "send", { state: "planned" })]}
        />,
      );
      expect(screen.getAllByRole("listitem").map((r) => r.getAttribute("aria-label"))).toEqual([
        "1. Web UI to Dispatcher: create task",
        "2. Dispatcher: validate",
        "3. Dispatcher to Web UI: ok, reply",
        "4. Dispatcher to Pipe: send, planned",
      ]);
    });

    it("without onSelect the rows are plain list items, not tab stops", () => {
      const { container } = render(<SequenceDiagram actors={actors} messages={steps} />);
      expect(screen.queryByRole("button")).toBeNull();
      expect(msg(container, "a").getAttribute("tabindex")).toBeNull();
    });

    it("with onSelect every step is a button: click, Enter and Space pick it; aria-pressed is the selection", async () => {
      const onSelect = vi.fn();
      render(<SequenceDiagram actors={actors} messages={steps} selectedId="b" onSelect={onSelect} />);
      const rows = screen.getAllByRole("button");
      expect(rows.map((r) => r.getAttribute("aria-pressed"))).toEqual(["false", "true", "false"]);
      await userEvent.click(rows[0]!);
      expect(onSelect).toHaveBeenLastCalledWith("a");
      rows[2]!.focus();
      await userEvent.keyboard("{Enter}");
      expect(onSelect).toHaveBeenLastCalledWith("c");
      await userEvent.keyboard(" ");
      expect(onSelect).toHaveBeenCalledTimes(3);
      expect(onSelect).toHaveBeenLastCalledWith("c");
    });
  });
});

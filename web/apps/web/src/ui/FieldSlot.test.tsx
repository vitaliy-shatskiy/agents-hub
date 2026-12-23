// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { FieldSlot, Prose, Textarea } from "./FieldSlot";

describe("FieldSlot", () => {
  it("reads by default with an Edit button that asks to edit", async () => {
    const onEdit = vi.fn();
    render(
      <FieldSlot title="Description" editing={false} onEdit={onEdit} editor={<div>editor</div>}>
        read view
      </FieldSlot>,
    );
    expect(screen.getByText("read view")).toBeTruthy();
    expect(screen.queryByText("editor")).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Edit" }));
    expect(onEdit).toHaveBeenCalledOnce();
  });

  it("editing swaps the body for the editor, notice above it, and hides Edit", () => {
    const { container } = render(
      <FieldSlot title="Design" editing onEdit={() => undefined} editor={<div>editor</div>} notice={<div>notice</div>}>
        read view
      </FieldSlot>,
    );
    expect(screen.queryByText("read view")).toBeNull();
    expect(screen.queryByRole("button", { name: "Edit" })).toBeNull();
    expect(container.querySelector(".ah-slot--editing")).not.toBeNull();
    const text = container.textContent;
    expect(text.indexOf("notice")).toBeLessThan(text.indexOf("editor"));
  });

  it("read-only has no Edit and never edits", () => {
    render(
      <FieldSlot title="Notes" note="append-only" readOnly editing onEdit={() => undefined} editor={<div>editor</div>}>
        read view
      </FieldSlot>,
    );
    expect(screen.queryByRole("button", { name: "Edit" })).toBeNull();
    expect(screen.getByText("read view")).toBeTruthy();
    expect(screen.getByText("append-only")).toBeTruthy();
  });

  it("waiting adds the 'waits for sign-in' chip", () => {
    render(
      <FieldSlot title="Design" editing={false} onEdit={() => undefined} waiting>
        text
      </FieldSlot>,
    );
    expect(screen.getByText("waits for sign-in")).toBeTruthy();
  });
});

describe("Prose", () => {
  it("renders paragraphs, lists, headings, quotes and inline marks", () => {
    const { container } = render(<Prose text={"## Head\nline one\nline two\n\n- a\n- b\n\n1. x\n\n> quoted **bold** `code`"} />);
    expect(container.querySelector("h4")!.textContent).toBe("Head");
    expect(container.querySelector("p")!.textContent).toBe("line one line two");
    expect(container.querySelectorAll("ul li")).toHaveLength(2);
    expect(container.querySelectorAll("ol li")).toHaveLength(1);
    expect(container.querySelector("blockquote strong")!.textContent).toBe("bold");
    expect(container.querySelector("blockquote code")!.textContent).toBe("code");
  });

  it("inline renders the marks without blocks", () => {
    const { container } = render(<Prose inline text="see [[memory]] and `x`" />);
    expect(container.querySelector("p")).toBeNull();
    expect(container.querySelector(".ah-wikilink")!.textContent).toBe("[[memory]]");
  });
});

describe("Textarea", () => {
  it("labels the field and shows an error message", () => {
    render(<Textarea label="Merged" invalid hint="Too long" />);
    const area = screen.getByLabelText("Merged");
    expect(area.getAttribute("aria-invalid")).toBe("true");
    expect(screen.getByText("Too long")).toBeTruthy();
  });
});

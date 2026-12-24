// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Button } from "./Button";

describe("Button", () => {
  it("is a plain button with a label; the default variant adds no variant class", async () => {
    const onClick = vi.fn();
    render(<Button onClick={onClick}>Save</Button>);
    const b = screen.getByRole("button", { name: "Save" });
    expect(b.getAttribute("type")).toBe("button");
    expect(b.className).toBe("ah-btn");
    await userEvent.click(b);
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it("variant, size and extra class land on the button; the shortcut is printed after the label", () => {
    render(
      <Button variant="danger" small kbd="Ctrl Enter" className="x">
        Delete
      </Button>,
    );
    const b = screen.getByRole("button");
    expect(b.className).toBe("ah-btn ah-btn--danger ah-btn--sm x");
    expect([...b.children].map((c) => c.className.split(" ")[0])).toEqual(["ah-btn__label", "ah-keys"]);
  });

  it("iconOnly drops the label and the shortcut and names the button by `label`", () => {
    const { container } = render(<Button iconOnly variant="ghost" icon="close" label="Close" kbd="Esc" />);
    const b = screen.getByRole("button", { name: "Close" });
    expect(b.className).toBe("ah-btn ah-btn--ghost ah-btn--icon");
    expect(b.getAttribute("title")).toBe("Close");
    expect(container.querySelector(".ah-btn__label")).toBeNull();
    expect(container.querySelector(".ah-kbd")).toBeNull();
  });

  it("disabled does not act", async () => {
    const onClick = vi.fn();
    render(
      <Button disabled onClick={onClick}>
        Go
      </Button>,
    );
    await userEvent.click(screen.getByRole("button"));
    expect(onClick).not.toHaveBeenCalled();
  });
});

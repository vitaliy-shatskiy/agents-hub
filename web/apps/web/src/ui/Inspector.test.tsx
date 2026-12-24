// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Inspector } from "./Inspector";

describe("Inspector", () => {
  it("prints the title, where the selection came from, the sections and the footer", () => {
    const { container } = render(
      <Inspector title="Fix the thing" source="from Waiting for you" footer={<button type="button">Close</button>}>
        <div className="ah-inspector__section">sections</div>
      </Inspector>,
    );
    expect(container.querySelector(".ah-inspector__title")!.textContent).toBe("Fix the thing");
    expect(container.querySelector(".ah-inspector__sub")!.textContent).toBe("from Waiting for you");
    expect(container.querySelector(".ah-inspector__actions")!.textContent).toBe("Close");
  });

  it("without a source there is no sub line", () => {
    const { container } = render(<Inspector title="T">x</Inspector>);
    expect(container.querySelector(".ah-inspector__sub")).toBeNull();
    expect(container.querySelector(".ah-inspector__actions")).toBeNull();
  });
});

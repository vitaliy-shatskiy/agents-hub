// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { location$, navigate, placeOf, places, settingsPlace } from "./routes";

describe("placeOf", () => {
  it("/settings and every page under it are Settings", () => {
    expect(placeOf("/settings")).toBe(settingsPlace);
    expect(placeOf("/settings/passkeys").id).toBe("settings");
    expect(placeOf("/settings/appearance?x=1").id).toBe("settings");
  });

  it("a path that only starts like /settings is not Settings", () => {
    expect(placeOf("/settingsx").id).toBe("unknown");
  });

  it("a task card is Tasks, in either view", () => {
    expect(placeOf("/tasks/DEMO-1?view=board").id).toBe("tasks");
    expect(placeOf("/tasks/DEMO-1").id).toBe("tasks");
  });

  it("the board is a view of Tasks, no place of its own: the stripe keeps five places", () => {
    expect(placeOf("/tasks?view=board").id).toBe("tasks");
    expect(placeOf("/tasks").id).toBe("tasks");
    expect(places.map((p) => p.id)).toEqual(["tasks", "facts", "graph", "atlas", "agents"]);
  });

  it("/agents and every path under it are Agents", () => {
    expect(placeOf("/agents").id).toBe("agents");
    expect(placeOf("/agents/runs?class=local").id).toBe("agents");
    expect(placeOf("/agentsx").id).toBe("unknown");
  });

  it("/ is Tasks; an address no screen has is its own place, never Tasks", () => {
    expect(placeOf("/").id).toBe("tasks");
    expect(placeOf("/?project=DEMO").id).toBe("tasks");
    expect(placeOf("/nowhere").id).toBe("unknown");
  });
});

afterEach(() => {
  vi.restoreAllMocks();
  navigate("/", true);
});

describe("history", () => {
  it("navigating to the location shown pushes no duplicate entry", () => {
    navigate("/tasks?project=DEMO");
    const before = history.length;
    navigate("/tasks?project=DEMO");
    expect(history.length).toBe(before);
    navigate("/facts");
    expect(history.length).toBe(before + 1);
    expect(location$.get()).toBe("/facts");
  });

  it.each(["ArrowLeft", "ArrowRight"])("Alt+%s never reaches a widget that would cancel the browser's Back or Forward", (key) => {
    const go = vi.spyOn(history, key === "ArrowLeft" ? "back" : "forward");
    const tree = document.body.appendChild(document.createElement("ul"));
    const widget = vi.fn((e: KeyboardEvent) => e.preventDefault());
    tree.addEventListener("keydown", widget);
    const e = new KeyboardEvent("keydown", { key, altKey: true, bubbles: true, cancelable: true });
    tree.dispatchEvent(e);
    expect(widget).not.toHaveBeenCalled();
    expect(e.defaultPrevented).toBe(false);
    expect(go).not.toHaveBeenCalled();
    tree.remove();
  });

  it("an arrow with Shift beside Alt is the widget's", () => {
    const tree = document.body.appendChild(document.createElement("ul"));
    const widget = vi.fn();
    tree.addEventListener("keydown", widget);
    tree.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowLeft", altKey: true, shiftKey: true, bubbles: true }));
    expect(widget).toHaveBeenCalledTimes(1);
    tree.remove();
  });

  it.each([3, 4])("mouse button %i never reaches a widget that would cancel the browser's Back or Forward", (button) => {
    const row = document.body.appendChild(document.createElement("div"));
    const cancel = vi.fn((e: Event) => e.preventDefault());
    for (const type of ["pointerdown", "pointerup", "mousedown", "mouseup", "auxclick"]) row.addEventListener(type, cancel);
    for (const type of ["pointerdown", "pointerup", "mousedown", "mouseup", "auxclick"]) {
      const e = new MouseEvent(type, { button, bubbles: true, cancelable: true });
      row.dispatchEvent(e);
      expect(e.defaultPrevented).toBe(false);
    }
    expect(cancel).not.toHaveBeenCalled();
    row.dispatchEvent(new MouseEvent("mouseup", { button: 0, bubbles: true, cancelable: true }));
    expect(cancel).toHaveBeenCalledTimes(1);
    row.remove();
  });
});

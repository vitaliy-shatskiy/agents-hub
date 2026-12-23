// @vitest-environment jsdom
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { projectList } from "../../shell/ProjectSwitcher";
import { toasts } from "../../shell/toasts";
import { fakeHub } from "../fakeHub";
import { NewTaskDialog } from "./NewTaskDialog";

const created = { data: { createTask: { id: "T20", displayId: "DEMO-20" } } };
const refusal = 'a P1 task needs acceptance criteria: add it with --acceptance "AC1: WHEN ... SHALL ... check: ..."';
const needP1 = "Acceptance criteria are required for a P1 task.";

let hub: ReturnType<typeof fakeHub>;
beforeEach(() => {
  toasts.set([]);
  act(() => projectList.set({ items: [{ id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true }], capped: false }));
});

async function openWith(priority: string, answer: () => unknown = () => created) {
  hub = fakeHub({ NewTaskDialogMutation: answer });
  const onClose = vi.fn();
  render(<NewTaskDialog open onClose={onClose} project="DEMO" />, { wrapper: hub.wrapper });
  const dialog = await screen.findByRole("dialog", { name: "New task" });
  await userEvent.type(within(dialog).getByLabelText("Title"), "A new thing");
  await userEvent.selectOptions(within(dialog).getByLabelText("Priority"), priority);
  return { dialog, onClose, create: () => within(dialog).getByRole("button", { name: /^Create/ }) };
}

describe("NewTaskDialog acceptance", () => {
  it("P1 with a blank acceptance: Create is disabled and says why; nothing is sent", async () => {
    const { dialog, create } = await openWith("P1");
    const field = within(dialog).getByLabelText("Acceptance");
    expect(field.tagName).toBe("TEXTAREA");
    expect(field.getAttribute("placeholder")).toMatch(/^AC1: WHEN .*SHALL .*check: /);
    await userEvent.type(field, "   ");
    expect(create().hasAttribute("disabled")).toBe(true);
    expect(within(dialog).getByText(needP1)).toBeTruthy();
    expect(create().getAttribute("aria-description")).toBe(needP1);
    // Enter in the title does not bypass the disabled button.
    await userEvent.type(within(dialog).getByLabelText("Title"), "{Enter}");
    expect(hub.named("NewTaskDialogMutation")).toHaveLength(0);
  });

  it("P1 with acceptance: Create sends it, trimmed", async () => {
    const { dialog, create, onClose } = await openWith("P1");
    await userEvent.type(within(dialog).getByLabelText("Acceptance"), "  AC1: WHEN x, y SHALL z. check: a test ");
    expect(create().hasAttribute("disabled")).toBe(false);
    await userEvent.click(create());
    await waitFor(() => expect(hub.named("NewTaskDialogMutation")).toHaveLength(1));
    expect(hub.named("NewTaskDialogMutation")[0]!.variables.input).toMatchObject({ priority: "P1", acceptance: "AC1: WHEN x, y SHALL z. check: a test" });
    await waitFor(() => expect(onClose).toHaveBeenCalled());
  });

  it("P3 with a blank acceptance: the field is optional and Create sends none", async () => {
    const { dialog, create } = await openWith("P3");
    expect(within(dialog).getByLabelText("Acceptance (optional)")).toBeTruthy();
    expect(within(dialog).queryByText(/Acceptance criteria are required/)).toBeNull();
    expect(create().hasAttribute("disabled")).toBe(false);
    await userEvent.click(create());
    await waitFor(() => expect(hub.named("NewTaskDialogMutation")).toHaveLength(1));
    expect(hub.named("NewTaskDialogMutation")[0]!.variables.input).toMatchObject({ priority: "P3", acceptance: null });
  });

  it("a refusal from the hub shows its message and keeps the dialog", async () => {
    const { dialog, create, onClose } = await openWith("P1", () => ({ errors: [{ message: refusal }], data: null }));
    await userEvent.type(within(dialog).getByLabelText("Acceptance"), "AC1: WHEN x SHALL y. check: z");
    await userEvent.click(create());
    expect(await within(dialog).findByText(`Not created: ${refusal}`)).toBeTruthy();
    expect(onClose).not.toHaveBeenCalled();
  });
});

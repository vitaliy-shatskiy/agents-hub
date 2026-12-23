// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { t } from "@agentshub/core/i18n/t";
import { toasts } from "../../shell/toasts";
import { DirectorySwitch } from "../DirectorySwitch";
import { checkAnswer, comparisonAnswer, dirNode, fakeDirHub, listAnswer, stepUpFetch } from "../dirs/fakeDirs";
import { dirRuns, targetOf, type DirView } from "../dirs/switchRun";
import { ImportDialog } from "./ImportDialog";
import { SwitchDialog } from "./SwitchDialog";

let get: Mock<(o: { signal: AbortSignal }) => Promise<unknown>>;
let fetchMock: Mock<(path: string, init?: RequestInit) => Promise<Response>>;
beforeEach(() => {
  toasts.set([]);
  dirRuns.set({});
  fetchMock = vi.fn(stepUpFetch());
  get = vi.fn<(o: { signal: AbortSignal }) => Promise<unknown>>(() => Promise.resolve({ toJSON: () => ({ id: "c1", type: "public-key" }) }));
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("PublicKeyCredential", { parseRequestOptionsFromJSON: (o: unknown) => o });
  Object.defineProperty(navigator, "credentials", { configurable: true, value: { get } });
});
afterEach(() => vi.unstubAllGlobals());

const view = (o: Partial<DirView> = {}): DirView => ({
  id: "P1",
  key: "key-of-P1",
  name: "P1",
  path: "C:\\memory\\P1",
  orgName: "Personal",
  state: "SHADOW",
  work: false,
  configOrder: 1,
  identical: true,
  differing: 0,
  noProject: false,
  cards: 3,
  facts: 9,
  shownBy: ["P1"],
  firstDifferingCard: null,
  importStepUp: { action: "import-directory", subject: "key-of-P1" },
  switchStepUp: { action: "switch-directory", subject: "key-of-P1" },
  switchBackStepUp: { action: "switch-back-directory", subject: "key-of-P1" },
  ...o,
});

const dialog = () => screen.getByRole("dialog");
const primaryOf = (label: string) => screen.queryByRole("button", { name: label });

describe("SwitchDialog", () => {
  it("switch back asks a passkey; cancel keeps the dialog and the row switched", async () => {
    get.mockRejectedValueOnce(new DOMException("cancelled", "NotAllowedError"));
    const hub = fakeDirHub({
      DirectorySwitchQuery: () => listAnswer([dirNode("P1", { state: "SWITCHED" })]),
      useComparisonsQuery: () => comparisonAnswer(),
      SwitchDialogCheckMutation: () => checkAnswer(),
    });
    render(<DirectorySwitch />, { wrapper: hub.wrapper });
    const row = await waitFor(() => {
      const r = document.querySelector<HTMLElement>('[data-row="P1"]');
      expect(r).toBeTruthy();
      return r!;
    });
    fireEvent.click(within(row).getByRole("button", { name: t("facts.dirs.switchBack") }));
    // No probe for a switch back: a switched directory always has the primary.
    await waitFor(() => expect(hub.named("SwitchDialogCheckMutation")).toHaveLength(1));
    expect(hub.named("SwitchDialogCheckMutation")[0]!.variables).toEqual({ id: "P1", back: true });
    const primary = await waitFor(() => {
      const b = primaryOf(t("facts.dirs.dialog.primaryBack"))!;
      expect(b.hasAttribute("disabled")).toBe(false);
      return b;
    });
    expect(dialog().textContent).toContain(t("facts.dirs.dialog.onDiskBack"));
    fireEvent.click(primary);
    await waitFor(() => expect(within(dialog()).getByText(t("facts.dirs.dialog.cancelled"))).toBeTruthy());
    expect(JSON.parse((fetchMock.mock.calls[0]![1] as RequestInit).body as string)).toEqual({ action: "switch-back-directory", subject: "key-of-P1" });
    expect(primaryOf(t("facts.dirs.dialog.primaryBack"))!.hasAttribute("disabled")).toBe(false);
    expect(hub.named("switchRunBackMutation")).toHaveLength(0);
    expect(fetchMock.mock.calls.some((c) => c[0] === "/auth/stepup/complete")).toBe(false);
    expect(dirRuns.get()).toEqual({});
    expect(within(row).getByText(t("facts.dirs.state.switched"))).toBeTruthy();
    // The open modal hides the page from the accessibility tree.
    expect(within(row).getByRole("button", { name: t("facts.dirs.switchBack"), hidden: true })).toBeTruthy();
  });

  it('the dialog names the files, the On disk line and the four steps (step 2 "keep the originals in the hub") before the passkey', async () => {
    const files = Array.from({ length: 50 }, (_, i) => `card-${i + 1}.md`);
    const hub = fakeDirHub({ SwitchDialogCheckMutation: () => checkAnswer({ cardFiles: files, cardFileCount: 53 }) });
    render(<SwitchDialog dir={view()} mode="switch" onClose={() => undefined} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(within(dialog()).getByText("card-50.md")).toBeTruthy());
    expect(hub.named("SwitchDialogCheckMutation")[0]!.variables).toEqual({ id: "P1", back: false });
    const text = dialog().textContent;
    expect(text).toContain("C:\\memory\\P1");
    expect(text).toContain("card-1.md");
    expect(text).toContain(t("facts.dirs.dialog.more", { n: 3 }));
    expect(text).toContain(t("facts.dirs.dialog.onDiskSwitch"));
    const steps = [...dialog().querySelectorAll("ol > li")].map((li) => li.firstChild!.textContent);
    expect(steps).toEqual(["compare byte for byte", "keep the originals in the hub", "mark the directory hub-owned", "write the generated files"]);
    expect(text).toContain(t("facts.dirs.dialog.step2Note"));
    expect(primaryOf(t("facts.dirs.dialog.primarySwitch"))!.hasAttribute("disabled")).toBe(false);
    expect(get).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("a check that is not ready shows its reasons and no primary; a work directory first warns", async () => {
    const reason = "another flip or unflip is in progress: C:\\memory\\P2";
    const hub = fakeDirHub({ SwitchDialogCheckMutation: () => checkAnswer({ ready: false, reasons: [reason], workBeforePersonal: true }) });
    render(<SwitchDialog dir={view({ work: true, orgName: "Acme" })} mode="switch" onClose={() => undefined} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(within(dialog()).getByText(reason)).toBeTruthy());
    expect(dialog().textContent).toContain(t("facts.dirs.dialog.workFirst"));
    expect(primaryOf(t("facts.dirs.dialog.primarySwitch"))).toBeNull();
  });

  it("a passkey the hub does not accept says try again; the dialog stays", async () => {
    fetchMock.mockImplementation((path: string) => Promise.resolve(path === "/auth/stepup/options" ? new Response(JSON.stringify({ challenge: "c" }), { status: 200 }) : new Response("{}", { status: 400 })));
    const hub = fakeDirHub({ SwitchDialogCheckMutation: () => checkAnswer() });
    const onClose = vi.fn();
    render(<SwitchDialog dir={view()} mode="switch" onClose={onClose} />, { wrapper: hub.wrapper });
    const primary = await waitFor(() => {
      const b = primaryOf(t("facts.dirs.dialog.primarySwitch"))!;
      expect(b.hasAttribute("disabled")).toBe(false);
      return b;
    });
    fireEvent.click(primary);
    await waitFor(() => expect(within(dialog()).getByText(t("facts.dirs.dialog.notAccepted"))).toBeTruthy());
    expect(onClose).not.toHaveBeenCalled();
    expect(hub.named("switchRunSwitchMutation")).toHaveLength(0);
  });

  it("Cancel while Windows Hello asks aborts the passkey and keeps the dialog", async () => {
    // A ceremony that ends only when its signal aborts, as the browser's does.
    get.mockImplementationOnce(({ signal }: { signal: AbortSignal }) => new Promise((_, reject) => signal.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")))));
    const hub = fakeDirHub({ SwitchDialogCheckMutation: () => checkAnswer() });
    const onClose = vi.fn();
    render(<SwitchDialog dir={view()} mode="switch" onClose={onClose} />, { wrapper: hub.wrapper });
    const primary = await waitFor(() => {
      const b = primaryOf(t("facts.dirs.dialog.primarySwitch"))!;
      expect(b.hasAttribute("disabled")).toBe(false);
      return b;
    });
    fireEvent.click(primary);
    await waitFor(() => expect(within(dialog()).getByText(t("facts.dirs.dialog.waiting"))).toBeTruthy());
    expect(primaryOf(t("facts.dirs.dialog.primarySwitch"))!.hasAttribute("disabled")).toBe(true);
    fireEvent.click(within(dialog()).getByRole("button", { name: new RegExp(`^${t("common.cancel")}`) }));
    await waitFor(() => expect(within(dialog()).getByText(t("facts.dirs.dialog.cancelled"))).toBeTruthy());
    expect(onClose).not.toHaveBeenCalled();
    expect(primaryOf(t("facts.dirs.dialog.primarySwitch"))!.hasAttribute("disabled")).toBe(false);
    await pastWindow(20);
    expect(fetchMock.mock.calls.some((c) => c[0] === "/auth/stepup/complete")).toBe(false);
    expect(hub.named("switchRunSwitchMutation")).toHaveLength(0);
    expect(dirRuns.get()).toEqual({});
    fireEvent.click(within(dialog()).getByRole("button", { name: new RegExp(`^${t("common.cancel")}`) }));
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it("Cancel while Windows Hello asks keeps the import dialog too", async () => {
    get.mockImplementationOnce(({ signal }: { signal: AbortSignal }) => new Promise((_, reject) => signal.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")))));
    const hub = fakeDirHub({});
    const onClose = vi.fn();
    render(<ImportDialog dir={view({ state: "NOT_IMPORTED" })} onClose={onClose} />, { wrapper: hub.wrapper });
    fireEvent.click(primaryOf(t("facts.dirs.dialog.primaryImport"))!);
    await waitFor(() => expect(within(dialog()).getByText(t("facts.dirs.dialog.waiting"))).toBeTruthy());
    fireEvent.click(within(dialog()).getByRole("button", { name: new RegExp(`^${t("common.cancel")}`) }));
    await waitFor(() => expect(within(dialog()).getByText(t("facts.dirs.dialog.cancelled"))).toBeTruthy());
    expect(onClose).not.toHaveBeenCalled();
    expect(hub.named("switchRunImportMutation")).toHaveLength(0);
  });

  it("a state this client does not know has no target, whatever the hub built for it", () => {
    // `toView` reads an unknown state as NOT_IMPORTED with its word kept; without this rule its import would be
    // offered.
    const unknown = view({ state: "NOT_IMPORTED", unknownState: "FROZEN" });
    expect(targetOf(view({ state: "NOT_IMPORTED" }), "import")).toEqual({ action: "import-directory", subject: "key-of-P1" });
    for (const mode of ["import", "switch", "back"] as const) expect(targetOf(unknown, mode)).toBeNull();
  });

  it("a row state that cannot take the action offers no passkey", async () => {
    const hub = fakeDirHub({ SwitchDialogCheckMutation: () => checkAnswer() });
    render(<SwitchDialog dir={view({ state: "NOT_IMPORTED", switchStepUp: null })} mode="switch" onClose={() => undefined} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(dialog().textContent).toContain(t("facts.dirs.importFirst")));
    expect(primaryOf(t("facts.dirs.dialog.primarySwitch"))).toBeNull();
    expect(hub.named("SwitchDialogCheckMutation")).toHaveLength(0);
  });
});

describe("ImportDialog", () => {
  it("names the root and that nothing on disk is written; the grant imports", async () => {
    const hub = fakeDirHub({
      switchRunImportMutation: () => ({ data: { importDirectory: { cards: 4, facts: 12, sourceLines: 40, linesLanded: 40, directory: { id: "P1", state: "SHADOW" } } } }),
    });
    const onClose = vi.fn();
    render(<ImportDialog dir={view({ state: "NOT_IMPORTED" })} onClose={onClose} />, { wrapper: hub.wrapper });
    expect(dialog().textContent).toContain("C:\\memory\\P1");
    expect(dialog().textContent).toContain(t("facts.dirs.dialog.onDiskImport"));
    fireEvent.click(primaryOf(t("facts.dirs.dialog.primaryImport"))!);
    await waitFor(() => expect(hub.named("switchRunImportMutation")).toHaveLength(1));
    expect(JSON.parse((fetchMock.mock.calls[0]![1] as RequestInit).body as string)).toEqual({ action: "import-directory", subject: "key-of-P1" });
    expect(onClose).toHaveBeenCalled();
    await waitFor(() => expect(toasts.get()[0]).toMatchObject({ tone: "success", text: t("facts.dirs.toast.importedText", { cards: 4, facts: 12, landed: 40, lines: 40 }) }));
  });
});

/** Flushes every pending answer and timer within `ms` on fake time, for a negative check. */
async function pastWindow(ms: number) {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
}

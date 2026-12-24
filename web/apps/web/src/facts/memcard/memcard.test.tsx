// @vitest-environment jsdom
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { parseFactsUrl, type FactsUrl } from "@agentshub/core/facts/filter";
import type { ChangedFact } from "@agentshub/core/facts/live";
import { sha256Hex } from "@agentshub/core/facts/fileView";
import { readOnlySession, setReadOnly } from "../../shell/readOnly";
import { toasts } from "../../shell/toasts";
import { fakeHub, type HubHandlers } from "../../tasks/fakeHub";
import type { FactsPaneProps } from "../FactsScreen";
import { cardViews, closeFactTab, factTabs } from "../tabs";
import { CardFactsView } from "./CardFactsView";
import { CardFileView } from "./CardFileView";
import { MemoryCardTab } from "./MemoryCardTab";

const enc = new TextEncoder();
const bomFixture = new Uint8Array(readFileSync(join(import.meta.dirname, "../../../../../../tests/AgentsHub.Memory.Tests/Fixtures/bom.md")));
const b64 = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64");
const hex = (bytes: Uint8Array) => createHash("sha256").update(bytes).digest("hex");

/** Frontmatter (lines 1-3), an empty line, then two facts (lines 5-6 and 7). */
const body = ["---", "name: sandbox-notes", "---", "", "- The hub listens on port 18960.", "  Why: the owner set it.", "- Builds run one at a time."];
const lf = (lines: string[]) => enc.encode(lines.join("\n") + "\n");

type Card = { id: string; slug: string; realPath: string; owner: "NONE" | "FILE" | "HUB" };
const card: Card = { id: "C1", slug: "sandbox-notes", realPath: "C:/m/sandbox-notes.md", owner: "HUB" };
const span = (displayId: string, firstLine: number, lastLine: number, freshness = "FRESH") => ({ fact: { id: `id-${displayId}`, displayId, freshness }, firstLine, lastLine });

function cardFile(bytes: Uint8Array, over: Record<string, unknown> = {}) {
  const text = new TextDecoder().decode(bytes);
  return {
    card,
    bytesBase64: b64(bytes),
    sha256: hex(bytes),
    size: bytes.length,
    tooLarge: false,
    missing: false,
    unreadable: null,
    hasBom: bytes[0] === 0xef,
    lineEnding: "LF",
    endsWithNewline: true,
    name: "sandbox-notes",
    type: "project",
    description: "Notes about the sandbox",
    generated: text,
    equal: true,
    firstDifference: null,
    spans: [span("F-311", 5, 6, "CHECK"), span("F-312", 7, 7)],
    ...over,
  };
}

let hub: ReturnType<typeof fakeHub>;
let fileAnswer: () => unknown;
let conflicts: unknown[];
let liveOn: ((c: ChangedFact[]) => void) | null;
let liveRefetch: (() => void) | null;
const handlers = (): HubHandlers => ({
  CardFileViewQuery: () => ({ data: { cardFile: fileAnswer() } }),
  MemoryCardTabConflictsQuery: () => ({ data: { memoryConflicts: conflicts } }),
  MemoryCardTabReviewedMutation: () => ({ data: { resolveConflict: { notWritten: [], fact: null } } }),
});

function pane(url: FactsUrl = parseFactsUrl("project=DEMO")) {
  return {
    url,
    filter: url.filter,
    setUrl: vi.fn<(u: FactsUrl, replace?: boolean) => void>(),
    scopeName: "DemoSandbox",
    active: true,
    live: {
      on: (fn: (c: ChangedFact[]) => void) => {
        liveOn = fn;
        return () => void (liveOn = null);
      },
      onRefetch: (fn: () => void) => {
        liveRefetch = fn;
        return () => void (liveRefetch = null);
      },
    },
  };
}

beforeEach(() => {
  fileAnswer = () => cardFile(lf(body));
  conflicts = [];
  liveOn = null;
  liveRefetch = null;
  hub = fakeHub(handlers());
});
afterEach(() => {
  for (const x of factTabs.get().open) closeFactTab(x.id);
  cardViews.set({});
});

const renderFile = (p = pane()) => ({ p, ...render(<CardFileView {...p} cardId="C1" />, { wrapper: hub.wrapper }) });
const strip = () => screen.findByRole("region", { name: "Card file" });
const lineOf = (container: HTMLElement, text: string) => [...container.querySelectorAll(".ah-code__line")].find((l) => l.textContent?.includes(text)) as HTMLElement;
const highlighted = (container: HTMLElement) => [...container.querySelectorAll(".ah-code__line--hl")].map((l) => l.querySelector(".ah-code__ln")?.textContent);

describe("CardFileView", () => {
  it("the strip shows the hash of the bytes received", async () => {
    fileAnswer = () => cardFile(bomFixture, { name: "with-bom", type: "user", description: "A UTF-8 file with a byte order mark", spans: [] });
    const { container } = renderFile();
    const s = await strip();
    const want = await sha256Hex(bomFixture);
    await waitFor(() => expect(s.textContent).toContain(`SHA-256 ${want}`));
    expect(s.textContent).toContain("with-bom");
    expect(s.textContent).toContain("A UTF-8 file with a byte order mark");
    expect(s.textContent).toContain("UTF-8 with BOM");
    expect(s.textContent).toContain("127 B");
    expect(s.textContent).toContain("file matches");
    expect(s.textContent).not.toContain("no final newline");
    expect(lineOf(container, "The file starts with a BOM.")).toBeTruthy();
    // The BOM is reported in the header strip, never as a character of line 1.
    expect(lineOf(container, "---").querySelector(".ah-code__text")?.textContent).toBe("---");
    expect(hub.named("CardFileViewQuery")[0]!.variables).toEqual({ card: "C1", scope: { project: "DEMO" } });
  });

  it("a hash mismatch shows no text", async () => {
    fileAnswer = () => ({ ...cardFile(bomFixture), sha256: hex(enc.encode("other bytes")) });
    const { container } = renderFile();
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("The file changed while it was sent: reload");
    expect(container.textContent).not.toContain("The file starts with a BOM.");
    expect(container.textContent).not.toContain("SHA-256");
    expect(container.querySelector(".ah-code")).toBeNull();
    fireEvent.click(within(alert).getByRole("button", { name: "Reload" }));
    await waitFor(() => expect(hub.named("CardFileViewQuery")).toHaveLength(2));
  });

  it("CRLF and BOM are said in the strip, the lines carry no CR", async () => {
    const bytes = new Uint8Array([0xef, 0xbb, 0xbf, ...enc.encode(body.join("\r\n") + "\r\n")]);
    fileAnswer = () => cardFile(bytes, { lineEnding: "CRLF" });
    const { container } = renderFile();
    const s = await strip();
    await waitFor(() => expect(s.textContent).toContain("CRLF"));
    expect(s.textContent).toContain("UTF-8 with BOM");
    const lines = [...container.querySelectorAll(".ah-code__line .ah-code__text")].map((l) => l.textContent);
    expect(lines).toEqual(body);
    expect(lines.some((l) => l?.includes("\r"))).toBe(false);
  });

  it("no final newline and mixed endings are said in the strip", async () => {
    fileAnswer = () => cardFile(enc.encode("---\r\nname: x\n---"), { spans: [] });
    renderFile();
    const s = await strip();
    await waitFor(() => expect(s.textContent).toContain("mixed"));
    expect(s.textContent).toContain("no final newline");
    expect(s.textContent).toContain("UTF-8");
    expect(s.textContent).not.toContain("with BOM");
  });

  it("too large, missing, unreadable and not UTF-8 show no text and say why", async () => {
    fileAnswer = () => ({ ...cardFile(lf(body)), bytesBase64: null, tooLarge: true, size: 2_000_000 });
    const a = renderFile();
    await screen.findByText("Too large to show here (over 1 MiB)");
    expect(a.container.textContent).toContain(`SHA-256 from the hub (not checked here: no bytes were sent) ${hex(lf(body))}`);
    expect(a.container.querySelector(".ah-code")).toBeNull();
    a.unmount();

    fileAnswer = () => ({ ...cardFile(lf(body)), bytesBase64: null, sha256: null, size: 0, missing: true });
    const b = renderFile();
    await screen.findByText("The file is not on disk: C:/m/sandbox-notes.md");
    expect(b.container.querySelector(".ah-code")).toBeNull();
    b.unmount();

    fileAnswer = () => ({ ...cardFile(lf(body)), bytesBase64: null, sha256: null, unreadable: "access denied" });
    const c = renderFile();
    await screen.findByText("The file could not be read: access denied");
    c.unmount();

    const latin1 = new Uint8Array([0x2d, 0x2d, 0x2d, 0x0a, 0xe9, 0x0a]);
    fileAnswer = () => cardFile(latin1, { generated: "---\n" });
    const d = renderFile();
    await screen.findByText("Not UTF-8: shown by hash only");
    expect(d.container.textContent).toContain(`SHA-256 ${hex(latin1)}`);
    expect(d.container.querySelector(".ah-code")).toBeNull();
  });

  it("a line click selects its fact", async () => {
    const { p, container } = renderFile();
    await waitFor(() => expect(lineOf(container, "Why: the owner set it.")).toBeTruthy());
    fireEvent.click(lineOf(container, "Why: the owner set it."));
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ selected: "F-311" }), true);
    expect(highlighted(container)).toEqual(["5", "6"]);
    fireEvent.click(lineOf(container, "Builds run one at a time."));
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ selected: "F-312" }), true);
    expect(highlighted(container)).toEqual(["7"]);
    fireEvent.click(lineOf(container, "name: sandbox-notes"));
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ selected: null }), true);
    expect(highlighted(container)).toEqual(["2"]);
  });

  it("the selected fact's span is painted and the stale chip walks the stale facts", async () => {
    fileAnswer = () => cardFile(lf(body), { spans: [span("F-311", 5, 6, "CHECK"), span("F-312", 7, 7, "CHECK")] });
    const { p, container } = renderFile(pane(parseFactsUrl("project=DEMO&fact=F-312")));
    await waitFor(() => expect(highlighted(container)).toEqual(["7"]));
    const chip = await screen.findByRole("button", { name: "2 stale facts" });
    fireEvent.click(chip);
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ selected: "F-311" }), true);
    expect(highlighted(container)).toEqual(["5", "6"]);
    fireEvent.click(chip);
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ selected: "F-312" }), true);
  });
});

/** A hand edit on line 5: the file says "18961", the facts generate "18960". */
const edited = body.map((l, i) => (i === 4 ? "- The hub listens on port 18961." : l));
const differs = (owner: Card["owner"] = "HUB", lines = edited) =>
  cardFile(lf(lines), {
    card: { ...card, owner },
    generated: body.join("\n") + "\n",
    equal: false,
    firstDifference: { line: 5, expected: body[4], actual: lines[4], reason: "a hand edit" },
  });

describe("CardRoundTrip", () => {
  it("file differs shows both texts with the difference marked", async () => {
    fileAnswer = () => differs();
    const { container } = renderFile();
    const s = await strip();
    await waitFor(() => expect(s.textContent).toContain("file differs"));
    const banner = container.querySelector(".ah-banner--warning")!;
    expect(banner.textContent).toContain("line 5, a hand edit");
    const field = container.querySelector(".ah-conflict")!;
    const sides = [...field.querySelectorAll(".ah-conflict__side")];
    expect(sides.map((x) => x.querySelector(".ah-conflict__name")?.textContent)).toEqual(["Generated from facts", "File on disk"]);
    const marked = (side: Element) => [...side.querySelectorAll(".ah-code__line--changed")].map((l) => l.querySelector(".ah-code__text")?.textContent);
    expect(marked(sides[0]!)).toEqual(["- The hub listens on port 18960."]);
    expect(marked(sides[1]!)).toEqual(["- The hub listens on port 18961."]);
    expect(sides[1]!.querySelector(".ah-code__line--changed .ah-code__mark")?.textContent).toBe("~");
  });

  it("file differs offers the file edit only, Keep the facts disabled with its reason", async () => {
    let read = 0;
    hub = fakeHub({ ...handlers(), CardRoundTripReadMutation: () => (read++, { data: { readCardFile: { changed: true, file: cardFile(lf(edited), { generated: edited.join("\n") + "\n" }) } } }) });
    fileAnswer = () => differs("HUB");
    const a = renderFile();
    const keep = await screen.findByRole("radio", { name: "Keep the facts" });
    expect((keep as HTMLButtonElement).disabled).toBe(true);
    expect(keep.getAttribute("title")).toBe("The hub never writes over a hand edit (spec 4.8): take it in, then edit the fact");
    expect(screen.queryByRole("radio", { name: "Merge" })).toBeNull();
    expect(a.container.textContent).toContain("Take the file edit: the hub reads the file again and takes the hand edit into its facts");
    const take = screen.getByRole("radio", { name: "Take the file edit" });
    fireEvent.click(take);
    expect(hub.named("CardRoundTripReadMutation")).toEqual([]);
    fireEvent.click(screen.getByRole("button", { name: "Take the file edit" }));
    await waitFor(() => expect(read).toBe(1));
    expect(hub.named("CardRoundTripReadMutation")[0]!.variables).toEqual({ card: "C1", scope: { project: "DEMO" } });
    await waitFor(() => expect(hub.named("CardFileViewQuery").length).toBeGreaterThanOrEqual(2));
    a.unmount();

    fileAnswer = () => differs("FILE");
    renderFile();
    const keepFile = await screen.findByRole("radio", { name: "Keep the facts" });
    expect(keepFile.getAttribute("title")).toBe("This directory is still file-owned: the file is the truth until it is switched");
    expect(screen.getByRole("radio", { name: "Import the file again" })).toBeTruthy();
    fireEvent.click(screen.getByRole("radio", { name: "Import the file again" }));
    expect(screen.getByRole("button", { name: "Import the file again" })).toBeTruthy();
  });

  it("still differing after the read says why and shows no button until the file's bytes change", async () => {
    hub = fakeHub({ ...handlers(), CardRoundTripReadMutation: () => ({ data: { readCardFile: { changed: false, file: differs() } } }) });
    fileAnswer = () => differs();
    const { container } = renderFile();
    fireEvent.click(await screen.findByRole("radio", { name: "Take the file edit" }));
    fireEvent.click(screen.getByRole("button", { name: "Take the file edit" }));
    await screen.findByText(/Reading the file again changed nothing/);
    expect(container.textContent).toContain("the hub cannot write this card back byte for byte (a hand edit, line 5). Edit the file so it round-trips; the hub reads it on save.");
    expect(screen.queryByRole("button", { name: "Take the file edit" })).toBeNull();
    const before = hub.named("CardFileViewQuery").length;
    act(() => liveRefetch?.());
    await waitFor(() => expect(hub.named("CardFileViewQuery").length).toBe(before + 1));
    await pastWindow(20);
    expect(screen.queryByRole("button", { name: "Take the file edit" })).toBeNull();
    expect(container.textContent).toContain("Reading the file again changed nothing");
    fileAnswer = () =>
      differs(
        "HUB",
        edited.map((l, i) => (i === 6 ? "- Builds run two at a time." : l)),
      );
    act(() => liveOn?.([{ id: "x" } as unknown as ChangedFact]));
    await waitFor(() => expect(lineOf(container, "Builds run two at a time.")).toBeTruthy());
    expect(container.textContent).not.toContain("Reading the file again changed nothing");
    fireEvent.click(screen.getByRole("radio", { name: "Take the file edit" }));
    expect(screen.getByRole("button", { name: "Take the file edit" })).toBeTruthy();
  });
});

describe("MemoryCardTab", () => {
  const renderTab = (view: "facts" | "file" | null, p = pane()) => ({ p, ...render(<MemoryCardTab {...p} cardId="C1" view={view} />, { wrapper: hub.wrapper }) });

  it("F switches Facts and File", async () => {
    const { p, container } = renderTab(null);
    const facts = screen.getByRole("radio", { name: "Facts" });
    expect(facts.getAttribute("aria-checked")).toBe("true");
    expect(facts.getAttribute("aria-keyshortcuts")).toBe("F");
    expect(hub.named("CardFileViewQuery")).toEqual([]);
    fireEvent.keyDown(window, { key: "f" });
    expect(screen.getByRole("radio", { name: "File" }).getAttribute("aria-checked")).toBe("true");
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ view: "file" }), true);
    expect(cardViews.get().C1).toBe("file");
    await waitFor(() => expect(hub.named("CardFileViewQuery")).toHaveLength(1));
    await waitFor(() => expect(container.querySelector(".ah-code")).toBeTruthy());
    fireEvent.keyDown(window, { key: "F" });
    expect(screen.getByRole("radio", { name: "Facts" }).getAttribute("aria-checked")).toBe("true");
    expect(p.setUrl).toHaveBeenLastCalledWith(expect.objectContaining({ view: "facts" }), true);
    fireEvent.keyDown(window, { key: "f", ctrlKey: true });
    expect(screen.getByRole("radio", { name: "Facts" }).getAttribute("aria-checked")).toBe("true");
    const input = document.createElement("input");
    document.body.append(input);
    fireEvent.keyDown(input, { key: "f" });
    expect(screen.getByRole("radio", { name: "Facts" }).getAttribute("aria-checked")).toBe("true");
    // A Cyrillic layout: typed in a field the key stays text, elsewhere it switches.
    fireEvent.keyDown(input, { key: "а", code: "KeyF" });
    expect(screen.getByRole("radio", { name: "Facts" }).getAttribute("aria-checked")).toBe("true");
    fireEvent.keyDown(window, { key: "а", code: "KeyF" });
    expect(screen.getByRole("radio", { name: "File" }).getAttribute("aria-checked")).toBe("true");
    input.remove();
  });

  it("an inactive tab leaves F alone; the view from the URL opens", () => {
    const p = { ...pane(), active: false };
    renderTab("file", p);
    expect(screen.getByRole("radio", { name: "File" }).getAttribute("aria-checked")).toBe("true");
    fireEvent.keyDown(window, { key: "f" });
    expect(screen.getByRole("radio", { name: "File" }).getAttribute("aria-checked")).toBe("true");
  });

  it("a content-kept notice shows the kept files and Mark reviewed closes it", async () => {
    conflicts = [
      { id: "FC-9", kind: "content-kept", notice: "notice - content kept beside the card for review at sandbox-notes.kept-1.md: two sessions wrote at once", revision: 4, card: { id: "C1" } },
      { id: "FC-10", kind: "content-kept", notice: "notice - content kept beside the card for review at other.kept-1.md: x", revision: 1, card: { id: "C2" } },
      { id: "FC-11", kind: "both", notice: "conflict", revision: 1, card: { id: "C1" } },
    ];
    const { container } = renderTab(null);
    await screen.findByText(/sandbox-notes\.kept-1\.md/);
    expect(container.textContent).not.toContain("other.kept-1.md");
    expect(hub.named("MemoryCardTabConflictsQuery")[0]!.variables).toEqual({ scope: { project: "DEMO" } });
    fireEvent.click(screen.getByRole("button", { name: "Mark reviewed" }));
    await waitFor(() => expect(container.textContent).not.toContain("sandbox-notes.kept-1.md"));
    expect(hub.named("MemoryCardTabReviewedMutation").map((c) => c.variables)).toEqual([{ id: "FC-9", revision: 4 }]);
  });

  it("a read-only agent session: Mark reviewed stays, a click gives the one info toast and sends nothing", async () => {
    setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 10, 12));
    toasts.set([]);
    try {
      conflicts = [{ id: "FC-9", kind: "content-kept", notice: "notice - content kept beside the card for review at sandbox-notes.kept-1.md: two sessions wrote at once", revision: 4, card: { id: "C1" } }];
      const { container } = renderTab(null);
      await screen.findByText(/sandbox-notes\.kept-1\.md/);
      fireEvent.click(screen.getByRole("button", { name: "Mark reviewed" }));
      fireEvent.click(screen.getByRole("button", { name: "Mark reviewed" }));
      // The link reads the write lock, so nothing is tried and no failure line appears.
      await act(async () => {
        await Promise.resolve();
      });
      expect(hub.named("MemoryCardTabReviewedMutation")).toEqual([]);
      expect(container.textContent).not.toContain("The notice could not be closed");
      expect(container.textContent).toContain("sandbox-notes.kept-1.md");
      expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
    } finally {
      readOnlySession.set(null);
      toasts.set([]);
    }
  });
});

describe("CardFactsView", () => {
  it("is the facts list with the card set", () => {
    const seen: FactsPaneProps[] = [];
    const List = (p: FactsPaneProps) => (seen.push(p), (<p>list</p>));
    render(<CardFactsView {...pane(parseFactsUrl("project=DEMO&stale=1"))} cardId="C1" list={List} />, { wrapper: fakeHub({}).wrapper });
    expect(screen.getByText("list")).toBeTruthy();
    const card = { card: "C1", stale: true, scope: { project: "DEMO", org: null } };
    expect(seen.at(-1)!.url.filter).toMatchObject(card);
    expect(seen.at(-1)!.filter).toMatchObject(card);
  });
});

describe("further cases", () => {
  /** The conflict sides come before the file's own body block. */
  const fileBlock = (container: HTMLElement) => [...container.querySelectorAll(".ah-code")].at(-1) as HTMLElement;
  // A line added by hand at 5: the server's spans still count the generated text (F-311 5-6, F-312 7).
  const shifted = [...body.slice(0, 4), "- Added by hand.", ...body.slice(4)];
  const shiftedAnswer = (over: Record<string, unknown> = {}) =>
    cardFile(lf(shifted), {
      generated: body.join("\n") + "\n",
      equal: false,
      firstDifference: { line: 5, expected: body[4], actual: "- Added by hand.", reason: "a hand edit" },
      spans: [span("F-311", 5, 6, "CHECK"), span("F-312", 7, 7, "CHECK")],
      ...over,
    });

  it("while the file differs no line maps to a fact", async () => {
    fileAnswer = () => shiftedAnswer();
    const { p, container } = renderFile(pane(parseFactsUrl("project=DEMO&fact=F-312")));
    await waitFor(() => expect(lineOf(fileBlock(container), "Why: the owner set it.")).toBeTruthy());
    // File line 7 is F-311's why; the generated text's line 7 is F-312.
    expect(highlighted(fileBlock(container))).toEqual([]);
    fireEvent.click(lineOf(fileBlock(container), "Why: the owner set it."));
    expect(p.setUrl).not.toHaveBeenCalled();
    expect(highlighted(fileBlock(container))).toEqual([]);
    expect((await strip()).textContent).toContain("2 stale facts");
    expect(screen.queryByRole("button", { name: "2 stale facts" })).toBeNull();
    expect(container.textContent).toContain("Lines map to facts only while the file matches what the hub generates.");
  });

  it("the first difference is marked in the file and its escaped texts are shown", async () => {
    fileAnswer = () => shiftedAnswer({ firstDifference: { line: 5, expected: "a\\r\\n", actual: "a\\n", reason: "line ending" } });
    const { container } = renderFile();
    await waitFor(() => expect(lineOf(fileBlock(container), "- Added by hand.")).toBeTruthy());
    const marked = [...fileBlock(container).querySelectorAll(".ah-code__line--changed")].map((l) => l.querySelector(".ah-code__ln")?.textContent);
    expect(marked).toEqual(["5"]);
    expect(lineOf(fileBlock(container), "- Added by hand.").querySelector(".ah-code__mark")?.textContent).toBe("~");
    expect(container.textContent).toContain("a\\r\\n");
    expect(container.textContent).toContain("a\\n");
  });

  it("a BOM in the generated text is no difference of line 1", async () => {
    const bytes = new Uint8Array([0xef, 0xbb, 0xbf, ...lf(edited)]);
    fileAnswer = () => ({ ...differs(), ...cardFile(bytes), card, generated: "\uFEFF" + body.join("\n") + "\n", equal: false, firstDifference: { line: 5, expected: body[4], actual: edited[4], reason: "a hand edit" } });
    const { container } = renderFile();
    await waitFor(() => expect(container.querySelector(".ah-conflict")).toBeTruthy());
    const sides = [...container.querySelectorAll(".ah-conflict__side")];
    const marked = (side: Element) => [...side.querySelectorAll(".ah-code__line--changed")].map((l) => l.querySelector(".ah-code__ln")?.textContent);
    expect(marked(sides[0]!)).toEqual(["5"]);
    expect(marked(sides[1]!)).toEqual(["5"]);
  });

  it("the stuck read is kept per card and bytes when the File view comes back", async () => {
    const c9 = { ...card, id: "C9" };
    hub = fakeHub({ ...handlers(), CardRoundTripReadMutation: () => ({ data: { readCardFile: { changed: false, file: { ...differs(), card: c9 } } } }) });
    fileAnswer = () => ({ ...differs(), card: c9 });
    const p = pane();
    render(<MemoryCardTab {...p} cardId="C9" view="file" />, { wrapper: hub.wrapper });
    fireEvent.click(await screen.findByRole("radio", { name: "Take the file edit" }));
    fireEvent.click(screen.getByRole("button", { name: "Take the file edit" }));
    await screen.findByText(/Reading the file again changed nothing/);
    fireEvent.keyDown(window, { key: "f" });
    expect(screen.queryByText(/Reading the file again changed nothing/)).toBeNull();
    fireEvent.keyDown(window, { key: "f" });
    await screen.findByText(/Reading the file again changed nothing/);
    expect(screen.queryByRole("button", { name: "Take the file edit" })).toBeNull();
  });

  it("a pick is dropped when a refetch brings other bytes", async () => {
    const { container } = renderFile();
    await waitFor(() => expect(lineOf(container, "Builds run one at a time.")).toBeTruthy());
    fireEvent.click(lineOf(container, "Builds run one at a time."));
    expect(highlighted(container)).toEqual(["7"]);
    act(() => liveRefetch?.());
    await waitFor(() => expect(hub.named("CardFileViewQuery")).toHaveLength(2));
    await pastWindow(20);
    expect(highlighted(container)).toEqual(["7"]);
    const next = [...body.slice(0, 6), "- Builds run two at a time."];
    fileAnswer = () => cardFile(lf(next));
    act(() => liveRefetch?.());
    await waitFor(() => expect(lineOf(container, "Builds run two at a time.")).toBeTruthy());
    expect(highlighted(container)).toEqual([]);
  });

  it("a differing file that cannot be shown says so and offers no choice", async () => {
    fileAnswer = () => ({ ...differs(), bytesBase64: null, tooLarge: true, size: 2_000_000 });
    const a = renderFile();
    await screen.findByText("This file cannot be compared here; open it on disk.");
    expect(screen.queryByRole("radio", { name: "Take the file edit" })).toBeNull();
    a.unmount();
    const latin1 = new Uint8Array([0x2d, 0x2d, 0x2d, 0x0a, 0xe9, 0x0a]);
    fileAnswer = () => ({ ...cardFile(latin1), equal: false, generated: "---\n", firstDifference: { line: 2, expected: "", actual: "\\xE9", reason: "a hand edit" } });
    renderFile();
    await screen.findByText("This file cannot be compared here; open it on disk.");
    expect(screen.queryByRole("radio", { name: "Take the file edit" })).toBeNull();
  });

  it("a failed read offers Reload and an empty file says so", async () => {
    let n = 0;
    hub = fakeHub({ ...handlers(), CardFileViewQuery: () => (n++ === 0 ? { errors: [{ message: "boom" }] } : { data: { cardFile: cardFile(new Uint8Array(0), { spans: [] }) } }) });
    const { container } = renderFile();
    fireEvent.click(await screen.findByRole("button", { name: "Reload" }));
    await screen.findByText("Empty file");
    expect(container.querySelector(".ah-code")).toBeNull();
  });
});

describe("more cases", () => {
  it("a stuck read gives way when the generated text changes over the same file", async () => {
    const c8 = { ...card, id: "C8" };
    hub = fakeHub({ ...handlers(), CardRoundTripReadMutation: () => ({ data: { readCardFile: { changed: false, file: { ...differs(), card: c8 } } } }) });
    fileAnswer = () => ({ ...differs(), card: c8 });
    render(<CardFileView {...pane()} cardId="C8" />, { wrapper: hub.wrapper });
    fireEvent.click(await screen.findByRole("radio", { name: "Take the file edit" }));
    fireEvent.click(screen.getByRole("button", { name: "Take the file edit" }));
    await screen.findByText(/Reading the file again changed nothing/);
    fileAnswer = () => ({ ...differs(), card: c8, generated: body.join("\n") + "\n- Builds wait for the gate.\n" });
    act(() => liveRefetch?.());
    await waitFor(() => expect(screen.queryByText(/Reading the file again changed nothing/)).toBeNull());
    fireEvent.click(screen.getByRole("radio", { name: "Take the file edit" }));
    expect(screen.getByRole("button", { name: "Take the file edit" })).toBeTruthy();
  });

  it("a difference in the BOM alone is named", async () => {
    const text = body.join("\n") + "\n";
    const bom = new Uint8Array([0xef, 0xbb, 0xbf, ...lf(body)]);
    const bomOnly = { equal: false, firstDifference: { line: 1, expected: "---", actual: "\\uFEFF---", reason: "byte order mark" } };
    fileAnswer = () => cardFile(bom, { ...bomOnly, generated: text });
    const a = renderFile();
    await waitFor(() => expect(a.container.querySelector(".ah-banner--warning")?.textContent).toContain("The only difference is the byte-order mark (BOM)"));
    a.unmount();
    fileAnswer = () => cardFile(lf(body), { ...bomOnly, generated: "\uFEFF" + text });
    const b = renderFile();
    await waitFor(() => expect(b.container.querySelector(".ah-banner--warning")?.textContent).toContain("The only difference is the byte-order mark (BOM)"));
    b.unmount();
    fileAnswer = () => cardFile(new Uint8Array([0xef, 0xbb, 0xbf, ...lf(edited)]), { ...bomOnly, generated: text });
    const c = renderFile();
    await waitFor(() => expect(c.container.querySelector(".ah-banner--warning")).toBeTruthy());
    expect(c.container.querySelector(".ah-banner--warning")?.textContent).not.toContain("byte-order mark (BOM)");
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

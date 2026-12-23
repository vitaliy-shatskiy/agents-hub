// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { cafeSets } from "@agentshub/core/atlas/testing/sets";
import { defaultAtlasUrl, type AtlasUrl } from "@agentshub/core/atlas/url";
import { atlasViewIds, type AtlasViewId } from "@agentshub/core/atlas/views";
import { AtlasFrame, type AtlasFrameProps } from "./AtlasFrame";
import type { AtlasHitGroup, AtlasHomeData } from "./types";

vi.mock("../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });

const at = "2026-10-10T12:05:00Z";

function cafeHome(o: { capped?: AtlasViewId; stale?: AtlasViewId } = {}): AtlasHomeData {
  return {
    cards: cafeSets().map(({ view, units }) => ({ view, units, capped: view === o.capped, generatedAt: at, stale: view === o.stale ? "source-changed" : null })),
    generation: { id: "g1", at, by: "push", slots: 3, added: 2, removed: 0, dropped: 0, attrsChanged: 0, problems: 0, notes: 0, counted: true },
    readAt: at,
  };
}

function frame(o: Partial<AtlasFrameProps> & { url?: AtlasUrl } = {}) {
  const onUrl = vi.fn();
  const props: AtlasFrameProps = {
    url: defaultAtlasUrl(),
    home: cafeHome(),
    set: null,
    then: null,
    loading: false,
    error: null,
    measure: null,
    viewport: { width: 1200, height: 800 },
    onUrl,
    onRefresh: vi.fn(),
    regenerated: 0,
    ...o,
  };
  const r = render(<AtlasFrame {...props} />);
  return { ...r, onUrl, props };
}

const cards = (c: HTMLElement) => [...c.querySelectorAll<HTMLElement>("article.ah-vcard")];
const counts = (card: HTMLElement) => card.querySelector(".ah-vcard__meta > span.ah-mono")!.textContent;

describe("AtlasHome", () => {
  it("home: 8 cards in README order, units and generated from atlasHome, the check chip on a card with a changed source, 2,000+ when capped", () => {
    const home = cafeHome({ stale: "hooks" });
    const big = {
      ...home,
      cards: home.cards.map((c) =>
        c.view === "landscape"
          ? {
              ...c,
              capped: true,
              units: [
                { unit: "nodes" as const, count: 2000 },
                { unit: "edges" as const, count: 6000 },
              ],
            }
          : c,
      ),
    };
    const { container } = frame({ home: big });

    const list = cards(container);
    expect(list.map((c) => c.dataset.view)).toEqual([...atlasViewIds]);
    expect(counts(list[0]!)).toBe("2,000+ nodes · 6,000+ edges");
    const dm = list.find((c) => c.dataset.view === "data-model")!;
    const units = home.cards.find((c) => c.view === "data-model")!.units;
    expect(counts(dm)).toBe(units.map((u) => t(`atlas.unit.${u.unit}.${u.count === 1 ? "one" : "other"}` as "atlas.unit.nodes.one", { count: u.count })).join(" · "));
    expect(dm.querySelector(".ah-vcard__gen")!.textContent).toContain(formatDateTime(new Date(at)));
    const chips = list.filter((c) => c.querySelector(".ah-vcard__meta .ah-chip"));
    expect(chips.map((c) => c.dataset.view)).toEqual(["hooks"]);
    expect(chips[0]!.querySelector("button.ah-vcard__title")!.getAttribute("title")).toBe(t("atlasFrame.stale.source"));
    expect([...container.querySelectorAll("[role='treeitem'] .ah-chip")].length).toBe(1);
  });

  it("a card's units = the view's View totals line (fixture sets)", () => {
    for (const { view, set, units } of cafeSets()) {
      const { container, unmount } = frame({ url: defaultAtlasUrl(view), set });
      const totals = [...container.querySelectorAll("[data-footer-totals] [data-footer^='atlas.unit.']")].map((x) => x.textContent);
      const home = cards(frame().container).find((c) => c.dataset.view === view)!;
      expect(totals, view).toEqual(counts(home).split(" · "));
      expect(totals.length, view).toBe(units.length);
      unmount();
    }
  });

  it("a card's first click selects it into the URL (node=, replaced) and fills the inspector; the second opens the view", () => {
    const url: AtlasUrl = { ...defaultAtlasUrl(), project: "DEMO" };
    const { container, onUrl, rerender, props } = frame({ url });
    const card = () => container.querySelector<HTMLElement>("article[data-view='decisions']")!;
    const title = () => card().querySelector<HTMLButtonElement>("button.ah-vcard__title")!;

    fireEvent.click(title());
    expect(onUrl).toHaveBeenCalledWith({ ...url, node: "decisions" }, false);
    expect(card().getAttribute("aria-current")).toBeNull();

    rerender(<AtlasFrame {...props} url={{ ...url, node: "decisions" }} />);
    expect(card().getAttribute("aria-current")).toBe("true");
    const inspector = container.querySelector(".ah-inspector")!;
    expect(inspector.querySelector(".ah-inspector__title")!.textContent).toBe(t("atlas.view.decisions.title"));
    expect(inspector.textContent).toContain(t("atlas.view.decisions.question"));
    expect(inspector.querySelector("[data-generated]")!.textContent).toContain(t("atlasFrame.by.push"));
    expect(card().classList.contains("ah-vcard--active")).toBe(false);
    fireEvent.focusIn(title());
    expect(card().classList.contains("ah-vcard--active")).toBe(true);
    fireEvent.focusOut(title());
    expect(card().classList.contains("ah-vcard--active")).toBe(false);

    onUrl.mockClear();
    fireEvent.click(title());
    expect(onUrl).toHaveBeenCalledWith({ ...defaultAtlasUrl("decisions"), project: "DEMO" }, true);
  });
  it("search lists six per view with 'n of m'; Enter opens the first on its node", () => {
    const hits = (prefix: string, n: number) => Array.from({ length: n }, (_, i) => ({ ref: `table:${prefix}${i}`, kind: "table", key: `${prefix}${i}`, label: `Orders ${i}`, work: false }));
    const search: AtlasHitGroup[] = [
      { view: "data-model", total: 15, hits: hits("ord_", 6) },
      {
        view: "landscape",
        total: 2,
        hits: [
          { ref: "skill:orders", kind: "skill", key: "orders", label: "orders", work: false },
          { ref: "rule:orders", kind: "rule", key: "orders", label: "orders", work: false },
        ],
      },
    ];
    const { container, onUrl } = frame({ url: { ...defaultAtlasUrl(), q: "Orders" }, search });

    const groups = [...container.querySelectorAll<HTMLElement>("[data-atlas-results] [data-group]")];
    expect(groups.map((g) => [g.dataset.group, g.querySelectorAll("[data-hit]").length, g.querySelector("[data-total]")!.textContent])).toEqual([
      ["data-model", 6, t("list.count", { shown: "6", total: "15" })],
      ["landscape", 2, "2"],
    ]);
    expect(container.querySelector("[data-atlas-footer] [data-footer='text']")!.textContent).toBe(t("atlasFrame.results.other", { count: "8" }));
    expect(cards(container)).toEqual([]);

    fireEvent.keyDown(container.querySelector("[data-atlas-search] input")!, { key: "Enter" });
    expect(onUrl).toHaveBeenCalledWith({ ...defaultAtlasUrl("data-model"), node: "table:ord_0" }, true);
    fireEvent.click(container.querySelector("[data-hit='rule:orders']")!);
    expect(onUrl).toHaveBeenLastCalledWith({ ...defaultAtlasUrl("landscape"), node: "rule:orders" }, true);
  });

  it("typing writes q (replaced); no result: an EmptyState naming what the search looks at", () => {
    const typed = frame();
    fireEvent.change(typed.container.querySelector("[data-atlas-search] input")!, { target: { value: "kettle" } });
    expect(typed.onUrl).toHaveBeenCalledWith({ ...defaultAtlasUrl(), q: "kettle" }, false);
    typed.unmount();

    const { container } = frame({ url: { ...defaultAtlasUrl(), q: "kettle" }, search: [] });
    expect(container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasFrame.noResult", { text: "kettle" }));
    expect(container.querySelector(".ah-emptystate")!.textContent).toContain(t("atlasFrame.noResultText"));
    expect(container.querySelector("[data-atlas-footer] [data-footer='text']")!.textContent).toBe(t("atlasFrame.results.other", { count: "0" }));
  });
});

describe("AtlasHome search errors", () => {
  it("the field takes at most 256 characters, and a refused search shows its error inside the results, without the skeleton", () => {
    const q = "x".repeat(300);
    const { container } = frame({ url: { ...defaultAtlasUrl(), q }, search: null, searchError: "The search text is longer than 256 characters" });

    expect(container.querySelector<HTMLInputElement>("[data-atlas-search] input")!.maxLength).toBe(256);
    const results = container.querySelector("[data-atlas-results]")!;
    expect(results.querySelector(".ah-banner")!.textContent).toContain(t("atlasFrame.searchFailed", { reason: "The search text is longer than 256 characters" }));
    expect(container.querySelector(".ah-skeleton")).toBeNull();
    expect(container.querySelector(".ah-atlas > .ah-banner")).toBeNull();
  });

  it("catalogue: a group of one result says so; the card inspector names push or refresh only for the card's own generation", () => {
    const one: AtlasHitGroup[] = [{ view: "landscape", total: 1, hits: [{ ref: "skill:brew", kind: "skill", key: "brew", label: "", work: false }] }];
    const s = frame({ url: { ...defaultAtlasUrl(), q: "brew" }, search: one });
    expect(s.container.querySelector("[data-group='landscape']")!.getAttribute("aria-label")).toBe(t("atlasFrame.searchGroup.one", { view: t("atlas.view.landscape.title"), count: "1" }));
    expect(t("atlasFrame.searchGroup.one", { view: "X", count: "1" })).toBe("X, 1 result");
    s.unmount();

    const older = cafeHome();
    const home: AtlasHomeData = { ...older, cards: older.cards.map((c) => (c.view === "hooks" ? { ...c, generatedAt: "2026-10-09T07:00:00Z" } : c)) };
    const own = frame({ url: { ...defaultAtlasUrl(), node: "decisions" }, home });
    expect(own.container.querySelector(".ah-inspector [data-generated]")!.textContent).toContain(t("atlasFrame.by.push"));
    own.unmount();
    const other = frame({ url: { ...defaultAtlasUrl(), node: "hooks" }, home });
    const generated = other.container.querySelector(".ah-inspector [data-generated]")!.textContent;
    expect(generated).toContain(formatDateTime(new Date("2026-10-09T07:00:00Z")));
    expect(generated).not.toContain(t("atlasFrame.by.push"));
  });
});

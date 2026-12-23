import { store } from "../state";

export const listTab = "facts";
export const importTab = "import";
export const directoriesTab = "directories";
export const cardTab = (cardId: string) => `card:${cardId}`;
export const cardOf = (tab: string): string | null => (tab.startsWith("card:") ? tab.slice("card:".length) : null);

export interface FactTabsState {
  /** A preview tab (single click) is replaced by the next one until pinned or edited. */
  open: { id: string; preview: boolean }[];
  active: string;
}

export const factTabs = store<FactTabsState>({ open: [], active: listTab });

export const cardViews = store<Readonly<Record<string, "facts" | "file">>>({});

export const cardLabels = store<Readonly<Record<string, string>>>({});

function openTab(id: string, pin: boolean): void {
  const s = factTabs.get();
  const at = s.open.findIndex((x) => x.id === id);
  if (at >= 0) {
    const open = pin && s.open[at]!.preview ? s.open.map((x, i) => (i === at ? { id, preview: false } : x)) : s.open;
    factTabs.set({ open, active: id });
    return;
  }
  const preview = s.open.findIndex((x) => x.preview);
  const tab = { id, preview: !pin };
  const open = preview >= 0 ? s.open.map((x, i) => (i === preview ? tab : x)) : [...s.open, tab];
  factTabs.set({ open, active: id });
}

export function openFact(displayId: string, pin = false): void {
  openTab(displayId, pin);
}

export function openCard(cardId: string, view?: "facts" | "file", pin = false): void {
  if (view && cardViews.get()[cardId] !== view) cardViews.set({ ...cardViews.get(), [cardId]: view });
  openTab(cardTab(cardId), pin);
}

export function openPlace(id: typeof importTab | typeof directoriesTab): void {
  openTab(id, true);
}

export function pinFactTab(id: string): void {
  const s = factTabs.get();
  if (!s.open.some((x) => x.id === id && x.preview)) return;
  factTabs.set({ ...s, open: s.open.map((x) => (x.id === id ? { id, preview: false } : x)) });
}

export function closeFactTab(id: string): void {
  const s = factTabs.get();
  const at = s.open.findIndex((x) => x.id === id);
  if (at < 0) return;
  const open = s.open.filter((x) => x.id !== id);
  const active = s.active !== id ? s.active : (open[at - 1]?.id ?? open[at]?.id ?? listTab);
  factTabs.set({ open, active });
}

export function showFactList(): void {
  const s = factTabs.get();
  if (s.active !== listTab) factTabs.set({ ...s, active: listTab });
}

export function tabPath(tab: string): string {
  if (tab === listTab) return "/facts";
  if (tab === importTab || tab === directoriesTab) return `/facts/${tab}`;
  const card = cardOf(tab);
  return card !== null ? `/facts/card/${encodeURIComponent(card)}` : `/facts/${encodeURIComponent(tab)}`;
}

export function pathTab(path: string): string | null {
  if (path === "/facts" || path === "/facts/") return listTab;
  if (!path.startsWith("/facts/")) return null;
  const rest = path.slice("/facts/".length);
  if (rest === importTab || rest === directoriesTab) return rest;
  if (rest.startsWith("card/")) return rest.length > "card/".length ? cardTab(decodeURIComponent(rest.slice("card/".length))) : listTab;
  const id = decodeURIComponent(rest);
  return /^F-[1-9]\d*$/.test(id) ? id : listTab;
}

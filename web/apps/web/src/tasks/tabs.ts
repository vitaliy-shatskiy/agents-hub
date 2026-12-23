import { store } from "../state";

export const listTab = "tasks";

export interface TabsState {
  open: { id: string; preview: boolean }[];
  active: string;
}

export const tabs = store<TabsState>({ open: [], active: listTab });

export function openTask(code: string, pin = false): void {
  const s = tabs.get();
  const at = s.open.findIndex((x) => x.id === code);
  if (at >= 0) {
    const open = pin && s.open[at]!.preview ? s.open.map((x, i) => (i === at ? { id: code, preview: false } : x)) : s.open;
    tabs.set({ open, active: code });
    return;
  }
  const preview = s.open.findIndex((x) => x.preview);
  const tab = { id: code, preview: !pin };
  const open = preview >= 0 ? s.open.map((x, i) => (i === preview ? tab : x)) : [...s.open, tab];
  tabs.set({ open, active: code });
}

export function pinTab(code: string): void {
  const s = tabs.get();
  if (!s.open.some((x) => x.id === code && x.preview)) return;
  tabs.set({ ...s, open: s.open.map((x) => (x.id === code ? { id: code, preview: false } : x)) });
}

export function closeTab(code: string): void {
  const s = tabs.get();
  const at = s.open.findIndex((x) => x.id === code);
  if (at < 0) return;
  const open = s.open.filter((x) => x.id !== code);
  const active = s.active !== code ? s.active : (open[at - 1]?.id ?? open[at]?.id ?? listTab);
  tabs.set({ open, active });
}

export function showList(): void {
  const s = tabs.get();
  if (s.active !== listTab) tabs.set({ ...s, active: listTab });
}

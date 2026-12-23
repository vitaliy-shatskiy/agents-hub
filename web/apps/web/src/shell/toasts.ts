import { store } from "../state";

export interface ToastItem {
  id: number;
  tone: "success" | "info" | "error";
  title: string;
  text: string;
}

export const toastMs = 8_000;

export const toastCap = 3;

export const toasts = store<ToastItem[]>([]);

let ids = 0;

export function toast(item: Omit<ToastItem, "id">): void {
  const id = ++ids;
  toasts.set([...toasts.get(), { ...item, id }].slice(-toastCap));
  if (item.tone !== "error") setTimeout(() => closeToast(id), toastMs);
}

export function closeToast(id: number): void {
  const list = toasts.get();
  if (list.some((x) => x.id === id)) toasts.set(list.filter((x) => x.id !== id));
}

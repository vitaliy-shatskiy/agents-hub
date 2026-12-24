import { pressedKey } from "../ui/shortcut";

export type UndoDirection = "undo" | "redo";

/** In a text field the browser's own undo stays. */
export function inTextField(target: EventTarget | null): boolean {
  const el = target instanceof HTMLElement ? target : null;
  return !!el && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName));
}

/** The preview's Enter applies only from elsewhere, so Enter on Cancel cancels and on a choice chooses. */
export function onControl(target: EventTarget | null): boolean {
  const el = target instanceof Element ? target : null;
  return !!el?.closest('button, a[href], input, textarea, select, [contenteditable="true"], [role="button"], [role="radio"], [role="checkbox"], [role="switch"], [role="option"], [role="tab"], [role="menuitem"]');
}

/** By physical key, in any layout. Null with Alt and in a text field. */
export function undoKey(e: { key: string; code?: string; shiftKey?: boolean; altKey: boolean; ctrlKey: boolean; metaKey: boolean; target: EventTarget | null }): UndoDirection | null {
  if (!(e.ctrlKey || e.metaKey) || e.altKey || inTextField(e.target)) return null;
  const key = pressedKey(e, ["z", "y"]);
  if (key === "z") return e.shiftKey ? "redo" : "undo";
  if (key === "y" && !e.shiftKey) return "redo";
  return null;
}

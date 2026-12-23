import { useEffect, useLayoutEffect, useRef, useState } from "react";
import "./layout.css";

/** In after 400 ms of rest, at once if another closed under 300 ms ago, out 100 ms after leaving. */
export const tipDelayMs = 400;
export const tipWarmMs = 300;
export const tipOutMs = 100;
export const tipChars = 400;

const textOf = (el: Element) => (el.textContent ?? "").replace(/\s+/g, " ").trim();
const capped = (s: string) => (s.length > tipChars ? `${s.slice(0, tipChars - 1)}…` : s);

function cut(el: HTMLElement) {
  if (!el.firstChild || el.children.length > 3 || el.clientWidth === 0) return false;
  const cs = window.getComputedStyle(el);
  if (cs.textOverflow === "ellipsis" && el.scrollWidth > el.clientWidth + 1) return true;
  const clamp = cs.getPropertyValue("-webkit-line-clamp") || (cs as unknown as { webkitLineClamp?: string }).webkitLineClamp;
  return !!clamp && clamp !== "none" && el.scrollHeight > el.clientHeight + 1;
}

/** Looks up to 8 ancestors for `title` or `data-tip`, or takes the whole text of a cut element. `data-tip=""` opts
 * out. An icon-only button says its `aria-label`. */
export function tipFor(start: Element | null): { el: HTMLElement; text: string } | null {
  for (let el = start, depth = 0; el && el !== document.body && depth < 8; el = el.parentElement, depth++) {
    if (!(el instanceof HTMLElement)) continue; // An icon's svg: its button answers.
    if (el.matches(".ah-tooltip-pop, .ah-tooltip, .ah-tip") || el.dataset.tip === "") return null;
    const own = el.getAttribute("title") || el.dataset.tip;
    if (own) return { el, text: own };
    if (cut(el)) {
      // A cut label inside a button that names itself shows the button's name, not the label.
      const owner = el.parentElement?.closest<HTMLElement>("button, [role=button]");
      if (owner?.dataset.tip === "") return null;
      const named = owner ? owner.getAttribute("title") || owner.dataset.tip : null;
      if (owner && named) return { el: owner, text: named };
      const text = textOf(el);
      return text ? { el, text: capped(text) } : null;
    }
    if (el.matches("button, [role=button]") && textOf(el) === "") {
      const label = el.getAttribute("aria-label");
      if (label) return { el, text: label };
    }
  }
  return null;
}

/** While a tooltip shows, `title` moves to `data-tip`, so the browser's own tooltip never doubles it. */
export function TooltipLayer() {
  const [tip, setTip] = useState<{ text: string; x: number; top: number; bottom: number } | null>(null);
  const ref = useRef<HTMLDivElement>(null);
  const timer = useRef<number | undefined>(undefined);
  const last = useRef(0);
  const cur = useRef<{ el: HTMLElement; text: string; moved?: boolean } | null>(null);
  const muted = useRef<HTMLElement | null>(null);
  const watch = useRef<MutationObserver | null>(null);

  const hide = useRef(() => {});
  hide.current = () => {
    window.clearTimeout(timer.current);
    watch.current?.disconnect();
    watch.current = null;
    const c = cur.current;
    if (c?.moved && c.el.dataset.tip) {
      // A title set while shown is already the newest one.
      if (!c.el.hasAttribute("title")) c.el.setAttribute("title", c.el.dataset.tip);
      delete c.el.dataset.tip;
    }
    if (c) last.current = Date.now();
    cur.current = null;
    setTip(null);
  };

  useEffect(() => {
    const show = (hit: { el: HTMLElement; text: string; moved?: boolean }) => {
      if (!hit.el.isConnected) return;
      const title = hit.el.getAttribute("title");
      if (title) {
        hit.el.dataset.tip = title;
        hit.el.removeAttribute("title");
        hit.moved = true;
        // The element renames itself while shown: the tooltip follows.
        if (typeof MutationObserver !== "undefined") {
          watch.current = new MutationObserver(() => {
            const next = hit.el.getAttribute("title");
            if (!next) return;
            hit.el.dataset.tip = next;
            hit.el.removeAttribute("title");
            hit.text = next;
            setTip((t) => (t ? { ...t, text: next } : t));
          });
          watch.current.observe(hit.el, { attributes: true, attributeFilter: ["title"] });
        }
      }
      cur.current = hit;
      const r = hit.el.getBoundingClientRect();
      setTip({ text: hit.text, x: r.left, top: r.top, bottom: r.bottom });
    };
    const want = (hit: { el: HTMLElement; text: string } | null, delay: number) => {
      window.clearTimeout(timer.current);
      if (!hit) {
        if (cur.current) timer.current = window.setTimeout(() => hide.current(), tipOutMs);
        return;
      }
      if (cur.current?.el === hit.el || muted.current === hit.el) return;
      const d = Date.now() - last.current < tipWarmMs || cur.current ? 0 : delay;
      timer.current = window.setTimeout(() => {
        if (cur.current) hide.current();
        show(hit);
      }, d);
    };
    const over = (e: PointerEvent) => {
      if (e.pointerType === "touch") return;
      const target = e.target as Node;
      if (ref.current?.contains(target)) {
        window.clearTimeout(timer.current);
        return;
      }
      if (muted.current && !muted.current.contains(target)) muted.current = null;
      want(tipFor(target instanceof Element ? target : null), tipDelayMs);
    };
    const focusIn = (e: FocusEvent) => {
      const el = e.target;
      if (!(el instanceof HTMLElement) || !el.matches(":focus-visible")) return;
      want(tipFor(el), tipDelayMs);
    };
    const focusOut = () => {
      window.clearTimeout(timer.current);
      if (cur.current) hide.current();
    };
    const key = (e: KeyboardEvent) => {
      if (e.key === "Escape" && cur.current) {
        muted.current = cur.current.el;
        hide.current();
      }
    };
    const down = () => {
      window.clearTimeout(timer.current);
      if (cur.current) {
        muted.current = cur.current.el;
        hide.current();
      }
    };
    const leaveWindow = (e: PointerEvent) => {
      if (!e.relatedTarget) want(null, 0);
    };
    document.addEventListener("pointerover", over);
    document.addEventListener("pointerout", leaveWindow);
    document.addEventListener("focusin", focusIn);
    document.addEventListener("focusout", focusOut);
    document.addEventListener("keydown", key, true);
    document.addEventListener("pointerdown", down, true);
    window.addEventListener("scroll", down, true);
    return () => {
      hide.current();
      document.removeEventListener("pointerover", over);
      document.removeEventListener("pointerout", leaveWindow);
      document.removeEventListener("focusin", focusIn);
      document.removeEventListener("focusout", focusOut);
      document.removeEventListener("keydown", key, true);
      document.removeEventListener("pointerdown", down, true);
      window.removeEventListener("scroll", down, true);
    };
  }, []);

  useLayoutEffect(() => {
    const el = ref.current?.firstElementChild as HTMLElement | null | undefined;
    if (!el || !tip) return;
    const w = el.offsetWidth;
    const h = el.offsetHeight;
    const below = tip.bottom + 6 + h <= window.innerHeight - 8;
    el.style.left = `${Math.round(Math.max(8, Math.min(window.innerWidth - w - 8, tip.x)))}px`;
    el.style.top = `${Math.round(below ? tip.bottom + 6 : Math.max(8, tip.top - 6 - h))}px`;
    el.setAttribute("data-place", below ? "below" : "above");
  });

  return (
    <div className="ah-tip-layer" ref={ref} onPointerLeave={() => (timer.current = window.setTimeout(() => hide.current(), tipOutMs))}>
      {tip && (
        <div className="ah-tooltip-pop" role="tooltip">
          {tip.text}
        </div>
      )}
    </div>
  );
}

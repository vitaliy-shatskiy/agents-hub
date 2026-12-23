import { Fragment, useLayoutEffect, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { AtlasFooterPart } from "@agentshub/core/atlas/footer";
import type { AtlasViewId } from "@agentshub/core/atlas/views";
import { FooterLine, type Hint } from "../ui/ShortcutHints";
import { grouped } from "./atlasText";

const zoomed: ReadonlySet<AtlasViewId> = new Set(["landscape", "decisions", "data-model"]);
const sheets: ReadonlySet<AtlasViewId> = new Set(["matrix", "dynamic"]);

export function atlasHints(view: AtlasViewId | null): Hint[] {
  if (view === null)
    return [
      { keys: "/", label: t("atlasFrame.hint.search") },
      { keys: "Enter", label: t("atlasFrame.hint.open") },
    ];
  const home = { keys: "G A", label: t("atlasFrame.hint.home") };
  if (sheets.has(view)) return [{ keys: "G A", label: t("atlasFrame.hint.atlasHome") }];
  return [
    { keys: "← ↑ ↓ →", label: t("atlasFrame.hint.move") },
    { keys: "Enter", label: t("atlasFrame.hint.drill") },
    { keys: "Backspace", label: t("atlasFrame.hint.up") },
    { keys: "F", label: t("atlasFrame.hint.fit") },
    ...(view === "project" ? [{ keys: "1 2 3 4", label: t("atlasFrame.hint.level") }] : zoomed.has(view) ? [{ keys: "+ -", label: t("atlasFrame.hint.zoom") }] : []),
    home,
  ];
}

/** Hides the hints when they do not fit beside the status line, so the status is never cut. atlas.css keeps the
 * hidden hints measurable. */
function useHintsOff(shown: boolean, hints: readonly Hint[] | undefined) {
  const ref = useRef<HTMLElement>(null);
  const [off, setOff] = useState(false);
  const hintsWidth = useRef(0);
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const read = () => {
      const line = el.querySelector<HTMLElement>(".ah-footline");
      const status = el.querySelector<HTMLElement>(".ah-footline__text");
      const box = el.querySelector<HTMLElement>(".ah-footline__hints");
      if (!line || !status) return;
      if (box && box.offsetWidth > 0) hintsWidth.current = box.offsetWidth;
      const gap = Number.parseFloat(getComputedStyle(line).columnGap) || 0;
      setOff(hintsWidth.current > 0 && status.scrollWidth + gap + hintsWidth.current > line.clientWidth);
    };
    read();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(read);
    ro.observe(el);
    for (const part of el.querySelectorAll(".ah-footline__text, .ah-footline__hints")) ro.observe(part);
    return () => ro.disconnect();
  }, [shown, hints]);
  return { ref, off };
}

/** Left: the status line and the view totals (D180); right: the key hints. */
export function AtlasFooter({ parts, text, hints }: { parts?: readonly AtlasFooterPart[]; text?: string | null; hints?: readonly Hint[] }) {
  const hintsOff = useHintsOff(Boolean(parts || text), hints);
  // No footer until there is something to say: hints alone do not count.
  if (!parts && !text) return null;
  const own = (parts ?? []).filter((x) => !x.totals);
  const totals = (parts ?? []).filter((x) => x.totals);
  const say = (x: AtlasFooterPart) => t(x.key, Object.fromEntries(Object.entries(x.args).map(([k, v]) => [k, typeof v === "number" ? grouped(v) : v])));
  const line = (list: readonly AtlasFooterPart[]) =>
    list.map((x, i) => (
      <Fragment key={`${x.key}:${i}`}>
        {i > 1 || (i === 1 && !(list[0]?.key === "atlas.footer.totals")) ? t("atlas.footer.join") : i === 1 ? " " : ""}
        <span data-footer={x.key}>{say(x)}</span>
      </Fragment>
    ));
  return (
    <footer className="ah-island__footer ah-atlas__footer" data-atlas-footer="" ref={hintsOff.ref} data-hints-off={hintsOff.off ? "" : undefined}>
      <FooterLine
        text={
          <>
            {text && (
              <span className="ah-atlas__footer-line" data-footer="text">
                {text}
              </span>
            )}
            {own.length > 0 && <span className="ah-atlas__footer-line">{line(own)}</span>}
            {/* The parts must be joined in the text content too, not only visually. */}
            {(text || own.length > 0) && totals.length > 0 && t("atlas.footer.join")}
            {totals.length > 0 && (
              <span className="ah-atlas__footer-line" data-footer-totals="">
                {line(totals)}
              </span>
            )}
          </>
        }
        hints={hints}
      />
    </footer>
  );
}

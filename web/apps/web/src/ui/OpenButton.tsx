import { Fragment, useEffect, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";

/** Hidden (its place kept) until its row or card is hovered or focused; not a tab stop. A click opens and never
 * selects first or starts a drag. */
export function OpenButton({ label, tip, onOpen, className }: { label: string; tip?: string; onOpen: () => void; className?: string }) {
  return (
    <button
      type="button"
      className={cx("ah-open", className)}
      tabIndex={-1}
      aria-label={label}
      title={tip ?? t("uiList.table.openTip")}
      onPointerDown={(e) => e.stopPropagation()}
      onMouseDown={(e) => e.stopPropagation()}
      onClick={(e) => {
        e.stopPropagation();
        onOpen();
      }}
    >
      <Icon name="arrow-up-right" />
    </button>
  );
}

/** Shown whole, broken only after a separator; never cut. */
export function PathText({ path, line }: { path: string; line?: string | number | null }) {
  const parts = path.split(/([\\/])/);
  return (
    <span className="ah-path">
      {parts.map((s, i) =>
        s === "\\" || s === "/" ? (
          <Fragment key={i}>
            {s}
            <wbr />
          </Fragment>
        ) : (
          s
        ),
      )}
      {line != null && line !== "" && <span className="ah-path__line">:{line}</span>}
    </span>
  );
}

/** "Copied" only when the browser confirms the copy. */
export function CopyButton({ text, label }: { text: string; label: string }) {
  const [on, setOn] = useState<"done" | "failed" | null>(null);
  const timer = useRef<number | undefined>(undefined);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const show = (v: "done" | "failed") => {
    setOn(v);
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => setOn(null), 1500);
  };
  const copy = () => {
    let w: Promise<void> | undefined;
    try {
      w = navigator.clipboard?.writeText(text);
    } catch {
      w = undefined; // A clipboard that throws is a blocked one.
    }
    if (!w || typeof w.then !== "function") return show("failed");
    w.then(
      () => show("done"),
      () => show("failed"),
    );
  };
  const shown = on === "done" ? t("common.copied") : on === "failed" ? t("common.notCopied") : label;
  return (
    <span className={cx("ah-copy", on === "done" && "ah-copy--done", on === "failed" && "ah-copy--failed")}>
      <button type="button" className="ah-btn ah-btn--ghost ah-btn--sm" title={on === "failed" ? t("common.notCopiedTip") : undefined} onClick={copy}>
        <Icon name={on === "done" ? "checkmark" : on === "failed" ? "warning-empty" : "copy"} />
        <span>{shown}</span>
      </button>
      <span className="ah-sr ah-visually-hidden" role="status">
        {on === "done" ? t("common.copiedStatus") : on === "failed" ? t("common.notCopiedStatus") : ""}
      </span>
    </span>
  );
}

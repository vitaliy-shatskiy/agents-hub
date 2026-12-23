import { Fragment } from "react";
import type { FooterPart } from "@agentshub/core/graph/footer";
import type { en } from "@agentshub/core/i18n/en";
import { t } from "@agentshub/core/i18n/t";
import { FooterLine } from "../ui/ShortcutHints";

export const grouped = (n: number) => String(n).replace(/\B(?=(\d{3})+(?!\d))/g, ",");

export function graphHints(path: boolean): { keys: string; label: string }[] {
  if (path)
    return [
      { keys: "1 2 3", label: t("graphFrame.hint.path") },
      { keys: "/", label: t("graphFrame.hint.otherEnd") },
      { keys: "Backspace", label: t("graphFrame.hint.back") },
    ];
  return [
    { keys: "← ↑ ↓ →", label: t("graphFrame.hint.move") },
    { keys: "Enter", label: t("graphFrame.hint.focus") },
    { keys: "Backspace", label: t("graphFrame.hint.back") },
    { keys: "/", label: t("graphFrame.hint.search") },
    { keys: "+ -", label: t("graphFrame.hint.depth") },
    { keys: "F", label: t("graphFrame.hint.fit") },
  ];
}

export function GraphFooter({ parts, depth, path = false }: { parts: readonly FooterPart[]; depth?: number; path?: boolean }) {
  return (
    <footer className="ah-island__footer ah-graph__footer" data-graph-footer="">
      <FooterLine
        text={
          <span className="ah-graph__footer-line">
            {parts.map((p, i) => (
              <Fragment key={p.key}>
                {i > 0 && " · "}
                <span data-footer={p.key}>{t(p.key as keyof typeof en, Object.fromEntries(Object.entries(p.args).map(([k, v]) => [k, typeof v === "number" ? grouped(v) : v])))}</span>
              </Fragment>
            ))}
            {depth !== undefined && (
              <>
                {" · "}
                <span data-footer="depth">{t("graphFrame.footerDepth", { depth })}</span>
              </>
            )}
          </span>
        }
        hints={graphHints(path)}
      />
    </footer>
  );
}

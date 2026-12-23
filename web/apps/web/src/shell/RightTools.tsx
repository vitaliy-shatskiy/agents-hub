import { useEffect, type ReactNode } from "react";
import type { IconName } from "@agentshub/core/icons";
import { t } from "@agentshub/core/i18n/t";
import { SideColumn } from "../ui/SideColumn";
import type { ScreenKey } from "../ui/layoutStore";
import { cx, Icon } from "../ui/ui";

export interface RightTool {
  id: string;
  icon: IconName;
  label: string;
  open: boolean;
  onOpen: (open: boolean) => void;
}

export function RightStripe({ tools }: { tools: readonly RightTool[] }) {
  return (
    <nav className="ah-stripe" aria-label={t("shell.rightStripe")} data-right-stripe="">
      {tools.map((x) => (
        <button key={x.id} type="button" className="ah-stripe__btn" data-stripe={x.id} aria-label={x.label} title={x.label} aria-pressed={x.open} onClick={() => x.onOpen(!x.open)}>
          <Icon name={x.icon} size={20} />
        </button>
      ))}
    </nav>
  );
}

export function RightColumn({ tools, overlay, screen, onClose, children }: { tools: readonly RightTool[]; overlay?: boolean; screen: ScreenKey; onClose?: () => void; children: ReactNode }) {
  if (overlay && onClose)
    return (
      <>
        <div className="ah-right ah-right--closed" data-right-column="">
          <RightStripe tools={tools} />
        </div>
        {tools.some((x) => x.open) && <OverlaySheet onClose={onClose}>{children}</OverlaySheet>}
      </>
    );
  if (overlay)
    return (
      <div className="ah-right__panes ah-overlay fixed top-12 right-2 bottom-8" style={{ zIndex: "var(--layer-sheet)" }}>
        {children}
      </div>
    );
  const closed = tools.every((x) => !x.open);
  return (
    <div className={cx("ah-right", closed && "ah-right--closed")} data-right-column="">
      {!closed && (
        <SideColumn screen={screen} side="right" className="ah-right__panes">
          {children}
        </SideColumn>
      )}
      <RightStripe tools={tools} />
    </div>
  );
}

const typing = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);

/** Esc outside a field, a menu or a dialog closes them before the card's own Esc. */
function OverlaySheet({ onClose, children }: { onClose: () => void; children: ReactNode }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || e.defaultPrevented || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || typing(e.target)) return;
      e.preventDefault();
      onClose();
    };
    // The capture phase, so the card's window listener sees the key as handled.
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [onClose]);
  return (
    // 40 px from the edge, so the stripe beside it keeps its clicks.
    <div className="ah-right__panes ah-overlay fixed top-12 right-10 bottom-8" style={{ zIndex: "var(--layer-sheet)" }}>
      {children}
    </div>
  );
}

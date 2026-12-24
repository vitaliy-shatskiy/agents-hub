import { useEffect, useRef, type ReactNode } from "react";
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

type RightColumnProps = { tools: readonly RightTool[]; screen: ScreenKey; children: ReactNode } & ({ overlay?: false; onClose?: never } | { overlay: boolean; onClose: () => void });

/** An overlay is a sheet that `onClose` closes, beside the stripe when there are tools. */
export function RightColumn({ tools, overlay, screen, onClose, children }: RightColumnProps) {
  if (overlay && tools.length > 0)
    return (
      <>
        <div className="ah-right ah-right--closed" data-right-column="">
          <RightStripe tools={tools} />
        </div>
        {tools.some((x) => x.open) && (
          <OverlaySheet beside onClose={onClose}>
            {children}
          </OverlaySheet>
        )}
      </>
    );
  if (overlay) return <OverlaySheet onClose={onClose}>{children}</OverlaySheet>;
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

/** The close button in the header of a sheet's first window. */
export function SheetClose({ label, onClose }: { label: string; onClose: () => void }) {
  return (
    <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon" aria-label={label} title={t("shell.closeTip")} onClick={onClose}>
      <Icon name="close" />
    </button>
  );
}

/** Esc outside a field, a menu or a dialog closes them before the card's own Esc. The focus of a closed sheet goes back
 * to where it was last outside it. */
function OverlaySheet({ beside, onClose, children }: { beside?: boolean; onClose: () => void; children: ReactNode }) {
  const sheet = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const el = sheet.current;
    let outside = document.activeElement;
    const onFocus = (e: FocusEvent) => {
      if (e.target instanceof Element && !el?.contains(e.target)) outside = e.target;
    };
    window.addEventListener("focusin", onFocus);
    return () => {
      window.removeEventListener("focusin", onFocus);
      // The focus of a removed element falls to the body.
      if (document.activeElement === document.body && outside instanceof HTMLElement && outside.isConnected) outside.focus();
    };
  }, []);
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
    // 40 px from the edge, so a stripe beside it keeps its clicks.
    <div ref={sheet} className={cx("ah-right__panes ah-overlay fixed top-12 bottom-8", beside ? "right-10" : "right-2")} style={{ zIndex: "var(--layer-sheet)" }}>
      {children}
    </div>
  );
}

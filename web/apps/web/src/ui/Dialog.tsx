import type { KeyboardEvent, ReactNode } from "react";
import { Dialog as AriaDialog, Heading, Modal, ModalOverlay } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { Button } from "./Button";
import type { IconName } from "@agentshub/core/icons";

export interface DialogAction {
  label: string;
  onPress: () => void;
  disabled?: boolean;
  danger?: boolean;
  tip?: string;
}

/** The primary is leftmost, then Cancel; with `row`, Cancel is leftmost and the primary rightmost. `Esc` and the
 * scrim call `onClose`; `Ctrl+Enter` presses the primary. */
export function Dialog({
  title,
  open,
  onClose,
  children,
  primary,
  danger,
  initialFocus,
  footerStart,
  row,
  cancelTip,
}: {
  title: string;
  open: boolean;
  onClose: () => void;
  children: ReactNode;
  primary?: { label: string; onPress: () => void; disabled?: boolean; kbd?: string; icon?: IconName; tip?: string };
  danger?: boolean;
  initialFocus?: "cancel" | "primary";
  footerStart?: ReactNode;
  row?: DialogAction[];
  cancelTip?: string;
}) {
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key !== "Enter" || !(e.ctrlKey || e.metaKey) || !primary || primary.disabled) return;
    e.preventDefault();
    e.stopPropagation();
    primary.onPress();
  };
  const primaryButton = primary && (
    <Button variant={danger ? "danger" : "primary"} icon={primary.icon} kbd={primary.kbd} disabled={primary.disabled} tip={primary.tip} autoFocus={initialFocus === "primary"} onClick={primary.onPress}>
      {primary.label}
    </Button>
  );
  const cancel = (
    <Button kbd={t("key.esc")} tip={cancelTip} autoFocus={initialFocus === "cancel"} onClick={onClose}>
      {t("common.cancel")}
    </Button>
  );
  return (
    <ModalOverlay isOpen={open} onOpenChange={(o) => !o && onClose()} isDismissable className="ah-layer ah-dialog-layer">
      <div className="ah-scrim" />
      {/* A row dialog is as wide as its row, so no label spills. A min-width, because the kit's width wins over a
          utility width and an ellipsis label hides a button's min-content. */}
      <Modal className={row ? "ah-dialog min-w-max max-w-[calc(100vw-2rem)]!" : "ah-dialog"}>
        <AriaDialog className="contents">
          <div className="contents" onKeyDown={onKeyDown}>
            <div className="ah-dialog__header">
              <Heading slot="title" className="ah-dialog__title">
                {title}
              </Heading>
              <Button variant="ghost" iconOnly icon="close" label={t("common.close")} onClick={onClose} />
            </div>
            <div className={row ? "ah-dialog__body [contain:inline-size]" : "ah-dialog__body"}>{children}</div>
            <div className={row ? "ah-dialog__footer max-sm:h-auto! max-sm:py-3!" : "ah-dialog__footer"}>
              {footerStart !== undefined && <div className="ah-dialog__footer-start">{footerStart}</div>}
              {row ? (
                // Equal columns, each as wide as the widest label.
                <div className="ml-auto grid flex-none auto-cols-fr grid-flow-col gap-3 max-sm:grid-flow-row max-sm:grid-cols-2">
                  {cancel}
                  {row.map((a) => (
                    <Button key={a.label} variant={a.danger ? "danger" : "default"} disabled={a.disabled} tip={a.tip} onClick={a.onPress}>
                      {a.label}
                    </Button>
                  ))}
                  {primaryButton}
                </div>
              ) : (
                <>
                  {primaryButton}
                  {cancel}
                </>
              )}
            </div>
          </div>
        </AriaDialog>
      </Modal>
    </ModalOverlay>
  );
}

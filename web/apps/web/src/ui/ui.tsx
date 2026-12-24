import { useState, type KeyboardEvent, type ReactNode, type SyntheticEvent } from "react";
import icons from "virtual:ah-icons";
import { t } from "@agentshub/core/i18n/t";
import type { IconName } from "@agentshub/core/icons";

export const cx = (...c: (string | false | null | undefined)[]) => c.filter(Boolean).join(" ");

const moves = new Set(["ArrowUp", "ArrowDown", "Home", "End", "PageUp", "PageDown"]);

/** React Aria focuses the row under the pointer and acts on the first click, so capture handlers stand in front:
 * hover only tints, the first click selects, the second acts. With `firstWhenNone` a key pressed while no row is marked
 * acts on the first one listed. */
export function useRowPick(act: (key: string) => void, keys: string[], firstWhenNone = false) {
  const [picked, setPicked] = useState<string | null>(null);
  const onPointer = (e: SyntheticEvent<HTMLElement>) => {
    const row = (e.target as Element).closest<HTMLElement>("[data-key]");
    if (!row || !e.currentTarget.contains(row)) return;
    const key = row.dataset.key!;
    if (key === picked || row.hasAttribute("data-focus-visible")) return;
    e.preventDefault();
    e.stopPropagation();
    if (e.type === "click") setPicked(key);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLElement>) => {
    if (!keys.includes(e.key)) {
      if (moves.has(e.key) || e.key.length === 1) setPicked(null);
      return;
    }
    if (e.currentTarget.querySelector("[data-focused]")?.hasAttribute("data-focus-visible")) return;
    e.preventDefault();
    e.stopPropagation();
    const key = picked ?? (firstWhenNone ? e.currentTarget.querySelector<HTMLElement>("[data-key][role=menuitem]")?.dataset.key : null);
    if (key != null) act(key);
  };
  return {
    isActive: (key: string, isFocusVisible: boolean) => isFocusVisible || key === picked,
    wrap: {
      onPointerDownCapture: onPointer,
      onPointerUpCapture: onPointer,
      onMouseDownCapture: onPointer,
      onMouseUpCapture: onPointer,
      onClickCapture: onPointer,
      onKeyDownCapture: onKeyDown,
    },
  };
}

export type Tone = "neutral" | "info" | "success" | "warning" | "error";

const toneIcon: Record<Tone, IconName> = { neutral: "unrelated", info: "info-filled", success: "success", warning: "warning", error: "exception" };

/** The set's own drawing for the size; only an icon without one at 12 or 20 is its 16 px drawing scaled. */
export function Icon({ name, size = 16, label }: { name: IconName; size?: 12 | 16 | 20; label?: string }) {
  const set = icons[name] ?? {};
  const native = set[size] ? size : 16;
  const [fill, markup] = set[native] ?? ["none", ""];
  return (
    <svg
      className="ah-icon"
      width={size}
      height={size}
      viewBox={`0 0 ${native} ${native}`}
      fill={fill}
      role={label ? "img" : undefined}
      aria-label={label}
      aria-hidden={label ? undefined : true}
      focusable="false"
      dangerouslySetInnerHTML={{ __html: markup }}
    />
  );
}

export interface BannerAction {
  label: string;
  onClick: () => void;
}

export function Banner({ tone, window, actions = [], children }: { tone: Exclude<Tone, "neutral">; window?: boolean; actions?: BannerAction[]; children: ReactNode }) {
  return (
    <div className={cx("ah-banner", `ah-banner--${tone}`, window && "ah-banner--window")} role={tone === "error" ? "alert" : "status"}>
      <span className="ah-banner__icon">
        <Icon name={tone === "info" ? "info-filled" : toneIcon[tone]} />
      </span>
      <div className="ah-banner__body">{children}</div>
      {actions.length > 0 && (
        <div className="ah-banner__actions">
          {actions.map((a) => (
            <button key={a.label} type="button" className="ah-link" onClick={a.onClick}>
              {a.label}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

export function InlineStatus({ tone = "neutral", busy, children }: { tone?: Tone; busy?: boolean; children: ReactNode }) {
  return (
    <p className={cx("ah-istatus", tone !== "neutral" && `ah-istatus--${tone}`)} role={tone === "error" ? "alert" : "status"} aria-live={tone === "error" ? "assertive" : "polite"} aria-busy={busy || undefined}>
      <Icon name={busy ? "spinner-static" : toneIcon[tone]} />
      <span>{children}</span>
    </p>
  );
}

export function Gate({ title, host, banner, footer, children }: { title: string; host?: string; banner?: ReactNode; footer?: ReactNode; children: ReactNode }) {
  return (
    <main className="ah-gate">
      <section className="ah-gate__island" aria-labelledby="gate-title">
        {banner && <div className="ah-gate__banner">{banner}</div>}
        <div className="ah-gate__body">
          <header className="ah-gate__head">
            <span className="ah-gate__product">{t("app.title")}</span>
            {host && <span className="ah-gate__host ah-mono">{host}</span>}
          </header>
          <h1 className="ah-gate__title" id="gate-title">
            {title}
          </h1>
          {children}
        </div>
        {footer && <footer className="ah-gate__foot">{footer}</footer>}
      </section>
    </main>
  );
}

export function CommandBlock({ command }: { command: string }) {
  const [copied, setCopied] = useState(false);
  return (
    <div className="ah-code ah-code--plain">
      <div className="ah-code__header">
        <span className="ah-code__title" />
        <button
          type="button"
          className="ah-code__copy"
          aria-label={copied ? t("common.copied") : t("common.copy")}
          onClick={() => {
            void navigator.clipboard?.writeText(command).then(
              () => setCopied(true),
              () => undefined,
            );
          }}
        >
          <Icon name="copy" />
        </button>
      </div>
      <div className="ah-code__scroll" tabIndex={0}>
        <pre className="ah-code__lines">
          <span className="ah-code__line">
            <span className="ah-code__text">{command}</span>
          </span>
        </pre>
      </div>
    </div>
  );
}

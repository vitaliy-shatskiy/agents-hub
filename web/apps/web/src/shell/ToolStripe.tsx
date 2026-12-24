import { useEffect } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "../ui/ui";
import { navigate, type Place } from "../routes";
import { ThemeMenu } from "./ThemeMenu";
import { screenOfPlace } from "../ui/layoutStore";

export function ToolStripe({ active, places }: { active: Place["id"]; places: readonly Place[] }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!e.altKey || e.ctrlKey || e.metaKey) return;
      // By the physical key, so every layout works.
      const digit = /^Digit([1-9])$/.exec(e.code);
      const place = digit ? places[Number(digit[1]) - 1] : undefined;
      if (!place) return;
      e.preventDefault();
      navigate(place.path);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [places]);
  return (
    <nav className="ah-stripe" aria-label={t("nav.label")}>
      {places.map((p, i) => (
        <span key={p.id} className="ah-tip">
          <button
            type="button"
            className={cx("ah-stripe__btn", p.id === active && "ah-stripe__btn--focused")}
            data-stripe={p.id}
            aria-label={t(p.label)}
            aria-pressed={p.id === active}
            aria-keyshortcuts={`Alt+${i + 1}`}
            onClick={() => navigate(p.path)}
          >
            <Icon name={p.icon} size={20} />
          </button>
          <span className="ah-tooltip" role="tooltip">
            <span>{t(p.label)}</span>
            <kbd className="ah-kbd">{t("key.alt", { n: i + 1 })}</kbd>
          </span>
        </span>
      ))}
      <span className="ah-stripe__spacer" />
      <ThemeMenu screen={screenOfPlace(active)} current={active === "settings"} />
    </nav>
  );
}

import { useEffect, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { setTheme, storedTheme, watchTheme, type ThemeChoice } from "../shell/theme";
import { SegmentedControl } from "../ui/SegmentedControl";

export function AppearancePage() {
  const [choice, setChoice] = useState<ThemeChoice>(storedTheme);
  useEffect(() => watchTheme(setChoice), []);
  const pick = (next: ThemeChoice) => {
    setTheme(next);
    setChoice(next);
  };
  return (
    <section className="ah-island min-w-0 flex-1" aria-labelledby="main-title">
      <header className="ah-island__header">
        <h2 className="ah-island__title" id="main-title">
          {t("settings.appearance")}
        </h2>
      </header>
      <div className="ah-island__body ah-settings__body ah-settings__body--page">
        <div className="ah-settings__field">
          <span>{t("settings.theme")}</span>
          <SegmentedControl<ThemeChoice>
            label={t("settings.theme")}
            value={choice}
            onChange={pick}
            items={[
              { id: "system", label: t("theme.system") },
              { id: "light", label: t("theme.light") },
              { id: "dark", label: t("theme.dark") },
            ]}
          />
        </div>
        <p className="ah-secondary ah-settings__text">{t("settings.themeNote")}</p>
      </div>
      <footer className="ah-island__footer">
        <span className="ah-secondary">{t("settings.themeFooter")}</span>
      </footer>
    </section>
  );
}

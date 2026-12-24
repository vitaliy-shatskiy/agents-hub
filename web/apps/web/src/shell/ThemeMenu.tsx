import { useEffect, useState } from "react";
import { Button, Header, Menu, MenuItem, MenuSection, MenuTrigger, Popover, Separator } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { navigate, settingsPlace } from "../routes";
import { cx, Icon, useRowPick } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import { resolveTheme, setTheme, storedTheme, watchTheme, type ThemeChoice } from "./theme";
import { resetScreenLayout, type ScreenKey } from "../ui/layoutStore";

const openSettings = () => navigate(settingsPlace.path);
const settingsKey = "open-settings";
const resetKey = "reset-layout";

/** A menu, never pressed. `Ctrl+Alt+S` opens Settings from anywhere in the shell. */
export function ThemeMenu({ screen = null, current = false }: { screen?: ScreenKey | null; current?: boolean }) {
  const [choice, setChoice] = useState<ThemeChoice>(storedTheme);
  const [open, setOpen] = useState(false);
  useEffect(() => watchTheme(setChoice), []);
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!e.ctrlKey || !e.altKey || e.metaKey || e.shiftKey) return;
      if (pressedKey(e, ["s"]) === null) return;
      e.preventDefault();
      openSettings();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);
  const pick = (next: ThemeChoice) => {
    setTheme(next);
    setChoice(next);
  };
  const rows = useRowPick(
    (key) => {
      if (key === settingsKey) openSettings();
      else if (key === resetKey) {
        if (screen) resetScreenLayout(screen);
      } else pick(key as ThemeChoice);
      setOpen(false);
    },
    ["Enter", " "],
  );
  const now = resolveTheme("system") === "light" ? t("theme.lightWord") : t("theme.darkWord");
  const items: { id: ThemeChoice; label: string }[] = [
    { id: "system", label: t("theme.systemNow", { theme: now }) },
    { id: "light", label: t("theme.light") },
    { id: "dark", label: t("theme.dark") },
  ];
  return (
    <MenuTrigger isOpen={open} onOpenChange={setOpen}>
      <Button className={cx("ah-stripe__btn", current && "ah-stripe__btn--focused")} aria-label={t("nav.settings")} aria-current={current ? "page" : undefined} data-stripe="settings">
        <Icon name="settings" size={20} />
      </Button>
      <Popover className="ah-overlay" placement="end bottom" offset={6}>
        <div className="contents" {...rows.wrap}>
          <Menu className="ah-menu">
            <MenuSection
              selectionMode="single"
              disallowEmptySelection
              selectedKeys={[choice]}
              onSelectionChange={(keys) => {
                const next = [...(keys as Set<ThemeChoice>)][0];
                if (next) pick(next);
              }}
            >
              <Header className="ah-menu__group">{t("theme.group")}</Header>
              {items.map((i) => (
                <MenuItem key={i.id} id={i.id} textValue={i.label} className={({ isFocusVisible }) => cx("ah-menu__item", rows.isActive(i.id, isFocusVisible) && "ah-menu__item--active")}>
                  {({ isSelected }) => (
                    <>
                      <span className="ah-menu__icon">{isSelected && <Icon name="checkmark" />}</span>
                      <span className="ah-menu__label">{i.label}</span>
                    </>
                  )}
                </MenuItem>
              ))}
            </MenuSection>
            <MenuSection>
              <MenuItem
                id={resetKey}
                textValue={t("theme.resetLayout")}
                isDisabled={screen === null}
                onAction={() => screen && resetScreenLayout(screen)}
                className={({ isFocusVisible }) => cx("ah-menu__item", rows.isActive(resetKey, isFocusVisible) && "ah-menu__item--active")}
              >
                <span className="ah-menu__icon">
                  <Icon name="undo" />
                </span>
                <span className="ah-menu__label">{t("theme.resetLayout")}</span>
              </MenuItem>
            </MenuSection>
            <Separator className="ah-menu__sep" />
            <MenuSection>
              <MenuItem id={settingsKey} textValue={t("settings.menuItem")} onAction={openSettings} className={({ isFocusVisible }) => cx("ah-menu__item", rows.isActive(settingsKey, isFocusVisible) && "ah-menu__item--active")}>
                <span className="ah-menu__icon" />
                <span className="ah-menu__label">{t("settings.menuItem")}</span>
                <span className="ah-menu__kbd">{t("settings.key")}</span>
              </MenuItem>
            </MenuSection>
          </Menu>
        </div>
      </Popover>
    </MenuTrigger>
  );
}

import { useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { location$, navigate } from "../routes";
import type { ScreenProps } from "../shell/screen";
import { useStore } from "../state";
import { ToolWindow } from "../ui/ToolWindow";
import { Tree, type TreeNode } from "../ui/Tree";
import { Icon } from "../ui/ui";
import { AppearancePage } from "./AppearancePage";
import { usePasskeysApi } from "./passkeysApi";
import { PasskeysPage } from "./PasskeysPage";
import type { IconName } from "@agentshub/core/icons";
import "./settings.css";

export type SettingsPage = "appearance" | "passkeys";

const pages: { id: SettingsPage; label: Parameters<typeof t>[0]; icon: IconName }[] = [
  { id: "appearance", label: "settings.appearance", icon: "eye" },
  { id: "passkeys", label: "settings.passkeys", icon: "permission" },
];

export function pageOf(loc: string): SettingsPage {
  const path = loc.split("?")[0]!;
  return path === "/settings/passkeys" ? "passkeys" : "appearance";
}

function SettingsTree({ page }: { page: SettingsPage }) {
  const [query, setQuery] = useState("");
  const q = query.trim().toLowerCase();
  const nodes: TreeNode[] = pages.filter((p) => t(p.label).toLowerCase().includes(q)).map((p) => ({ id: p.id, label: t(p.label), icon: p.icon }));
  const go = (id: string) => navigate(`/settings/${id}`);
  return (
    <div className="ah-settings__left">
      <ToolWindow title={t("settings.title")}>
        <div className="ah-settings__nav">
          <label className="ah-input">
            <Icon name="search" />
            <input name="settings-find" className="ah-input__el" type="search" placeholder={t("settings.find")} aria-label={t("settings.find")} value={query} onChange={(e) => setQuery(e.target.value)} />
          </label>
          {nodes.length > 0 ? (
            <Tree label={t("settings.pages")} nodes={nodes} selectedId={page} onSelect={go} expanded={new Set()} onExpand={() => undefined} onOpen={(n) => go(n.id)} />
          ) : (
            <p className="ah-secondary">{t("settings.noMatch")}</p>
          )}
        </div>
      </ToolWindow>
    </div>
  );
}

export function SettingsScreen({ children }: ScreenProps) {
  const page = pageOf(useStore(location$));
  const api = usePasskeysApi();
  const left = <SettingsTree page={page} />;
  if (page === "passkeys") return <PasskeysPage api={api}>{(s) => children({ left, ...s })}</PasskeysPage>;
  return children({ left, main: <AppearancePage /> });
}

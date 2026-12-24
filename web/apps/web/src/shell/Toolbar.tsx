import { useEffect, useState, type ReactNode } from "react";
import { Button, Header, Menu, MenuItem, MenuSection, MenuTrigger, Popover, Toolbar as AriaToolbar } from "react-aria-components";
import { useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import type { OrgScope } from "@agentshub/core/tasks/filter";
import { location$, navigate, placeOf } from "../routes";
import { useStore } from "../state";
import { loadTreeCounts } from "../tasks/TaskTree";
import { Kbd } from "../ui/Kbd";
import { cx, Icon, useRowPick } from "../ui/ui";
import { changeBus } from "./changeBus";
import { OrgFilter } from "./OrgFilter";
import { loadProjects, projectList, ProjectSwitcher } from "./ProjectSwitcher";
import { scopeKey } from "./WaitingCounter";

const orgs: readonly OrgScope[] = ["all", "personal", "work"];

export function scopeOf(loc: string): { projects: string[] | null; org: OrgScope } {
  const p = new URLSearchParams(loc.split("?")[1] ?? "");
  const projects = p.getAll("project").filter(Boolean);
  const org = p.get("org");
  return { projects: projects.length > 0 ? projects : null, org: (orgs as readonly string[]).includes(org ?? "") ? (org as OrgScope) : "all" };
}

export function withScope(loc: string, project: string | null, org: OrgScope): string {
  const [path, query = ""] = loc.split("?");
  const p = new URLSearchParams(query);
  const rest = [...p.entries()].filter(([k]) => k !== "project" && k !== "org");
  const next = new URLSearchParams([...(project ? [["project", project]] : []), ...(org !== "all" ? [["org", org]] : []), ...rest]);
  const s = next.toString();
  return `${path}${s ? `?${s}` : ""}`;
}

const settleMs = 250;

export function Toolbar({
  viewer,
  agent = false,
  marker = null,
  modes,
  hubStatus,
  onSearch,
  onSignOut,
}: {
  viewer: string;
  agent?: boolean;
  marker?: ReactNode;
  modes: ReactNode;
  hubStatus: ReactNode;
  onSearch: () => void;
  onSignOut: () => void;
}) {
  const env = useRelayEnvironment();
  const [open, setOpen] = useState(false);
  const rows = useRowPick(() => {
    setOpen(false);
    onSignOut();
  }, ["Enter", " "]);
  const loc = useStore(location$);
  const projects = useStore(projectList);
  const scope = scopeOf(loc);
  const key = scopeKey(scope);
  const current = scope.projects?.length === 1 ? scope.projects[0]! : null;
  const onTasks = placeOf(loc).id === "tasks";

  useEffect(() => void loadProjects(env), [env]);

  // Off the Tasks screen a task or label change reads the count again.
  useEffect(() => {
    const s = scopeOf(location$.get());
    // On the Tasks screen the screen reads the counts itself: one request per scope change.
    if (!onTasks) void loadTreeCounts(env, s);
    let timer: ReturnType<typeof setTimeout> | undefined;
    let projectTimer: ReturnType<typeof setTimeout> | undefined;
    const off = changeBus.on((e) => {
      if (e.entity === "project" || e.truncated) {
        clearTimeout(projectTimer);
        projectTimer = setTimeout(() => void loadProjects(env, true), settleMs);
      }
      if (!onTasks && (e.truncated || e.entity === "task" || e.entity === "task-label")) {
        clearTimeout(timer);
        timer = setTimeout(() => void loadTreeCounts(env, s), settleMs);
      }
    });
    return () => {
      off();
      clearTimeout(timer);
      clearTimeout(projectTimer);
    };
  }, [env, key, onTasks]);

  return (
    <AriaToolbar aria-label={t("toolbar.label")} className="ah-topbar">
      <div className="ah-topbar__side">
        <ProjectSwitcher projects={projects?.items ?? []} capped={projects?.capped ?? false} current={current} onPick={(k) => navigate(withScope(loc, k, scope.org))} />
        <OrgFilter value={scope.org} onChange={(org) => navigate(withScope(loc, current, org))} />
        <div className="ah-topbar__nav">
          <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon" aria-label={t("shell.back")} title={t("shell.back")} onClick={() => history.back()}>
            <Icon name="arrow-left" />
          </button>
          <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon" aria-label={t("shell.forward")} title={t("shell.forward")} onClick={() => history.forward()}>
            <Icon name="arrow-right" />
          </button>
        </div>
      </div>
      <div className="ah-topbar__search">
        <button type="button" className="ah-input ah-topbar__field" aria-label={t("toolbar.searchLabel")} aria-keyshortcuts="Control+K" onClick={onSearch} data-toolbar="search">
          <Icon name="search" />
          <span className="ah-input__el ah-topbar__placeholder">{t("toolbar.search")}</span>
          <Kbd>{t("key.palette")}</Kbd>
        </button>
      </div>
      <div className="ah-topbar__side ah-topbar__side--end">
        {marker}
        {modes}
        {hubStatus}
        {agent ? (
          <span className="ah-topbar__agent" title={t("session.agent", { name: viewer })} data-toolbar="account">
            <Icon name="agents" />
            {viewer}
          </span>
        ) : (
          <MenuTrigger isOpen={open} onOpenChange={setOpen}>
            <Button className="ah-btn ah-btn--ghost" aria-label={t("session.menu", { name: viewer })} data-toolbar="account">
              <Icon name="user" />
              <span className="ah-btn__label">{viewer}</span>
              <Icon name="chevron-down" />
            </Button>
            <Popover className="ah-overlay" placement="bottom end" offset={4}>
              <div className="contents" {...rows.wrap}>
                <Menu className="ah-menu" onAction={(key) => key === "signout" && onSignOut()}>
                  <MenuSection>
                    <Header className="ah-menu__group">{t("session.menu", { name: viewer })}</Header>
                    <MenuItem id="signout" textValue={t("session.signOut")} className={({ isFocusVisible }) => cx("ah-menu__item", rows.isActive("signout", isFocusVisible) && "ah-menu__item--active")}>
                      <span className="ah-menu__icon">
                        <Icon name="exit" />
                      </span>
                      <span className="ah-menu__label">{t("session.signOut")}</span>
                    </MenuItem>
                  </MenuSection>
                </Menu>
              </div>
            </Popover>
          </MenuTrigger>
        )}
      </div>
    </AriaToolbar>
  );
}

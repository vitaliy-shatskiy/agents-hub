import { useState } from "react";
import { Button, MenuTrigger, Popover } from "react-aria-components";
import { fetchQuery, graphql } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { store } from "../state";
import { MenuBody, type MenuSpec } from "../ui/ContextMenu";
import { ProjectBadge } from "../ui/ProjectBadge";
import { cx, Icon } from "../ui/ui";
import type { ProjectSwitcherQuery } from "./__generated__/ProjectSwitcherQuery.graphql";

export interface ScopeProject {
  key: string;
  name: string;
  colourSlot: number | null;
  work: boolean;
  confirmed: boolean;
}

export interface ProjectItem extends ScopeProject {
  id: string;
}

/** The switcher lists this many and says when there are more. */
export const switcherCap = 50;

/** One list for the switcher and the tree, so a confirmed project recolours both. */
export const projectList = store<{ items: ProjectItem[]; capped: boolean } | null>(null);

const projectsQuery = graphql`
  query ProjectSwitcherQuery {
    projects(first: 50) {
      edges {
        node {
          id
          key
          name
          colourSlot
          work
          confirmed
        }
      }
      pageInfo {
        hasNextPage
      }
    }
  }
`;

const loads = new WeakMap<IEnvironment, Promise<void>>();

/** One read per environment at a time; a failed read leaves the list as it was. */
export function loadProjects(env: IEnvironment, again = false): Promise<void> {
  const running = loads.get(env);
  if (running) return running;
  if (!again && projectList.get() !== null) return Promise.resolve();
  const p = fetchQuery<ProjectSwitcherQuery>(env, projectsQuery, {}, { fetchPolicy: "network-only" })
    .toPromise()
    .then(
      (d) => {
        if (!d) return;
        projectList.set({
          items: d.projects.edges.map(({ node }) => ({ ...node, colourSlot: node.colourSlot ?? null })),
          capped: d.projects.pageInfo.hasNextPage,
        });
      },
      () => undefined,
    )
    .finally(() => loads.delete(env));
  loads.set(env, p);
  return p;
}

export function putProject(p: ProjectItem): void {
  const list = projectList.get();
  if (!list) return;
  projectList.set({ ...list, items: list.items.map((x) => (x.id === p.id ? p : x)) });
}

export function tintSlot(p: ScopeProject | null | undefined): number | null {
  if (!p || !p.confirmed || p.colourSlot === null) return null;
  return Math.max(1, Math.min(8, Math.round(p.colourSlot)));
}

export function ScopeBadge({ project, short }: { project: ScopeProject; short?: boolean }) {
  if (project.confirmed) return <ProjectBadge color={project.colourSlot} code={short ? project.key : undefined} name={project.name} short={short} work={project.work} />;
  return (
    <span className="ah-project">
      <span className="ah-swatch ah-swatch--none" aria-hidden="true" />
      <span className="ah-project__name">{project.name}</span>
      <span className="ah-project__state text-text-secondary">{t("shell.scope.unconfirmed")}</span>
    </span>
  );
}

export function ProjectSwitcher(p: { projects: ScopeProject[]; capped: boolean; current: string | null; onPick: (key: string | null) => void }) {
  const [open, setOpen] = useState(false);
  const cur = p.current === null ? null : (p.projects.find((x) => x.key === p.current) ?? null);
  const slot = tintSlot(cur);
  const confirmed = p.projects.filter((x) => x.confirmed);
  const unconfirmed = p.projects.filter((x) => !x.confirmed);
  const items: MenuSpec[] = [
    { id: "*", label: t("shell.scope.all"), checked: p.current === null },
    { group: p.capped ? t("shell.scope.capped", { n: switcherCap }) : t("shell.scope.projects") },
    ...confirmed.map((x) => ({ id: x.key, label: x.name, kbd: x.key, checked: x.key === p.current })),
    ...(unconfirmed.length > 0 ? [{ group: t("shell.scope.notConfirmed") }, ...unconfirmed.map((x) => ({ id: x.key, label: t("shell.scope.unconfirmedName", { name: x.name }), kbd: x.key, checked: x.key === p.current }))] : []),
  ];
  return (
    <div className={cx("ah-topbar__scope", slot !== null && `ah-tint ah-project-${slot}`)} data-toolbar="scope">
      <MenuTrigger isOpen={open} onOpenChange={setOpen}>
        <Button className="ah-btn ah-btn--ghost" aria-label={t("shell.scope.menu")}>
          {cur ? <ScopeBadge project={cur} /> : <span>{p.current ?? t("shell.scope.all")}</span>}
          <Icon name="chevron-down" />
        </Button>
        <Popover className="ah-overlay" placement="bottom start" offset={4}>
          <MenuBody
            items={items}
            label={t("shell.scope.label")}
            onPick={(entry) => {
              setOpen(false);
              p.onPick(entry.id === "*" ? null : entry.id);
            }}
          />
        </Popover>
      </MenuTrigger>
    </div>
  );
}

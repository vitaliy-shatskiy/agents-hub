import { useContext, useEffect, type ReactNode } from "react";
import { graphql, useLazyLoadQuery } from "react-relay";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { fromGql, type DisplayStatus, type Priority as PriorityLevel } from "@agentshub/core/tasks/vocab";
import { projectList } from "../../shell/ProjectSwitcher";
import { useStore } from "../../state";
import { Button } from "../../ui/Button";
import { Chip } from "../../ui/Chip";
import { EmptyState } from "../../ui/EmptyState";
import { FieldSlot, Prose } from "../../ui/FieldSlot";
import { Inspector } from "../../ui/Inspector";
import { LinkList, type LinkRow } from "../../ui/LinkList";
import { ProjectBadge } from "../../ui/ProjectBadge";
import { Priority, TaskStatus } from "../../ui/TaskStatus";
import { Banner, cx, Icon, InlineStatus } from "../../ui/ui";
import { openTask } from "../tabs";
import type { AsOfCardQuery, AsOfCardQuery$data } from "./__generated__/AsOfCardQuery.graphql";
import { Attempt, readOptions } from "./attempt";
import { setAsOf, showMoment } from "./AsOfControl";
import { useTaskRead } from "./useTaskRead";

const query = graphql`
  query AsOfCardQuery($code: String!, $at: DateTime!) {
    task(displayId: $code) {
      id
      rowId
      displayId
      type
      title
      status
      priority
      size
      hours
      description
      design
      acceptance
      deferUntil
      dueAt
      labels
      createdAt
      work
      project {
        id
        key
        name
        colourSlot
        work
        confirmed
      }
      links(first: 100) {
        items {
          linkId
          other {
            status
          }
        }
      }
      asOf(at: $at) {
        seq
        at
        revision
        title
        type
        status
        priority
        size
        hours
        description
        design
        acceptance
        deferUntil
        dueAt
        labels
        links {
          linkId
          type
          outgoing
          readiness
          otherDisplayId
          otherTitle
          otherStatus
        }
      }
    }
  }
`;

type Task = NonNullable<AsOfCardQuery$data["task"]>;
type Then = NonNullable<Task["asOf"]>;

const typing = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);

/** `Esc` goes back too, outside a field, a menu or a dialog. */
export function AsOfBanner({ code, asOf, active = true }: { code: string; asOf: string; active?: boolean }) {
  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || e.defaultPrevented || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || typing(e.target)) return;
      e.preventDefault();
      setAsOf(null);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active]);
  return (
    <Banner tone="info" actions={[{ label: t("tasksCard.asOf.back"), onClick: () => setAsOf(null) }]}>
      {t("tasksCard.asOf.banner", { code, at: showMoment(asOf) })}
    </Banner>
  );
}

/** Equal when both are empty or equal; instants compare by moment, not by text. */
const same = <T,>(a: T | null | undefined, b: T | null | undefined) => (a ?? null) === (b ?? null);
const sameMoment = (a: string | null | undefined, b: string | null | undefined) => (a == null || b == null ? a == null && b == null : new Date(a).getTime() === new Date(b).getTime());
const sameSet = (a: readonly string[], b: readonly string[]) => a.length === b.length && [...a].sort().every((x, i) => x === [...b].sort()[i]);

function Changed({ now }: { now?: string }) {
  return (
    <Chip tone="info" icon="history" title={now ? t("tasksCard.asOf.changedTip", { value: now }) : undefined}>
      {t("tasksCard.asOf.changed")}
    </Chip>
  );
}

function TextSlot({ title, value, changed }: { title: string; value: string | null; changed: boolean }) {
  return (
    <FieldSlot title={title} readOnly editing={false} onEdit={() => undefined} note={undefined}>
      {changed && <Changed />}
      {value ? <Prose text={value} className="max-w-[760px]" /> : <p className="ah-secondary">{t("tasksCard.field.empty")}</p>}
    </FieldSlot>
  );
}

function DateSlot({ field, then, now, withTime }: { field: "deferUntil" | "dueAt"; then: string | null | undefined; now: string | null | undefined; withTime: boolean }) {
  const show = (v: string | null | undefined) => (v ? (withTime ? formatDateTime(new Date(v)) : formatDate(new Date(v))) : t("tasksCard.field.empty"));
  return (
    <FieldSlot title={t(`tasksCard.field.${field}`)} readOnly editing={false} onEdit={() => undefined}>
      {!sameMoment(then, now) && <Changed now={show(now)} />}
      <p className={cx("ah-mono", !then && "ah-secondary")}>{show(then)}</p>
    </FieldSlot>
  );
}

/** A task the card's scope may not see shows its id only. */
function ThenLinks({ task, then }: { task: Task; then: Then }) {
  const projects = useStore(projectList);
  const now = new Map(task.links.items.map((l) => [l.linkId, l.other ? fromGql(l.other.status) : null]));
  const visible: LinkRow[] = [];
  const hidden: Then["links"][number][] = [];
  for (const l of then.links) {
    if (l.otherTitle == null || l.otherStatus == null) {
      hidden.push(l);
      continue;
    }
    const status = fromGql(l.otherStatus);
    const current = now.get(l.linkId);
    const project = projects?.items.find((p) => p.key === l.otherDisplayId.split("-")[0]);
    visible.push({
      id: l.linkId,
      type: l.type,
      outgoing: l.outgoing,
      readiness: l.readiness,
      code: l.otherDisplayId,
      title: l.otherTitle,
      status,
      color: project?.colourSlot ?? null,
      work: project?.work ?? false,
      statusNote: current && current !== status ? t("tasksCard.asOf.thenNow", { status: t(`uiList.status.${current}`) }) : t("tasksCard.asOf.then"),
    });
  }
  const changed = !sameSet(
    then.links.map((l) => String(l.linkId)),
    task.links.items.map((l) => String(l.linkId)),
  );
  return (
    <section className="ah-slot" aria-label={t("tasksCard.links.title")}>
      <div className="ah-slot__head">
        <h4 className="ah-slot__title">{t("tasksCard.links.title")}</h4>
        {changed && <Changed />}
        <span className="ah-slot__rule" />
      </div>
      <LinkList links={visible} total={visible.length} onOpen={(code) => openTask(code)} readOnly />
      {hidden.length > 0 && (
        <ul className="ah-links" aria-label={t("tasksCard.links.hidden")}>
          {hidden.map((l) => (
            <li key={l.linkId} className="ah-links__row" title={t("tasksCard.links.hiddenTip")}>
              <Icon name={l.outgoing ? "arrow-right" : "arrow-left"} size={12} label={l.outgoing ? t("uiRecord.links.outgoing") : t("uiRecord.links.incoming")} />
              <span className="ah-mono">{l.type}</span>
              <span className="ah-mono">{l.otherDisplayId}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function CardAsOf({ code, asOf, active }: { code: string; asOf: string; active: boolean }) {
  const data = useLazyLoadQuery<AsOfCardQuery>(query, { code, at: asOf }, readOptions(useContext(Attempt)));
  const task = data.task;
  if (!task) return <EmptyState icon="task" title={t("tasksCard.missing", { code })} />;
  const then = task.asOf;
  if (!then)
    return (
      <div className="flex flex-col gap-3 p-3">
        <AsOfBanner code={code} asOf={asOf} active={active} />
        <EmptyState icon="history" title={t("tasksCard.asOf.didNotExist", { code, at: showMoment(asOf) })} actions={<Button onClick={() => setAsOf(null)}>{t("tasksCard.asOf.back")}</Button>} />
      </div>
    );

  const status = fromGql(then.status);
  const typeChanged = !same(then.type, task.type);
  const statusChanged = status !== fromGql(task.status);
  const priorityChanged = then.priority !== task.priority;
  const sizeChanged = !same(then.size, task.size);
  const hoursChanged = !same(then.hours, task.hours);
  const labelsChanged = !sameSet(then.labels, task.labels);
  return (
    <div className="flex flex-col gap-3 p-3" role="region" aria-label={t("tasksCard.asOf.region", { code, at: showMoment(asOf) })}>
      <AsOfBanner code={code} asOf={asOf} active={active} />
      <header className="flex flex-col gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <ProjectBadge color={task.project.colourSlot ?? null} code={task.project.key} name={task.project.name} short work={task.work} />
          <span className="ah-mono">{task.displayId}</span>
          <Chip>{then.type}</Chip>
          {typeChanged && <Changed now={task.type} />}
          <span className="ah-secondary">{t("tasksCard.head.created", { at: formatDateTime(new Date(task.createdAt)) })}</span>
        </div>
        <FieldSlot title={t("tasksCard.field.title")} readOnly editing={false} onEdit={() => undefined}>
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="ah-title">{then.title}</h2>
            {!same(then.title, task.title) && <Changed now={task.title} />}
          </div>
        </FieldSlot>
        <div className="flex flex-wrap items-center gap-2">
          <TaskStatus status={status} deferUntil={then.deferUntil ?? null} />
          {statusChanged && <Changed now={t(`uiList.status.${fromGql(task.status)}`)} />}
          <Priority value={then.priority as PriorityLevel} />
          {priorityChanged && <Changed now={task.priority} />}
          {then.size && <Chip>{t("tasksCard.head.size", { size: then.size })}</Chip>}
          {sizeChanged && <Changed now={task.size ?? t("tasksCard.field.empty")} />}
          {then.hours != null && <span className="ah-mono">{t("tasksCard.head.hours", { hours: then.hours })}</span>}
          {hoursChanged && <Changed now={task.hours != null ? t("tasksCard.head.hours", { hours: task.hours }) : t("tasksCard.field.empty")} />}
          {then.labels.map((l) => (
            <Chip key={l} variant="tag">
              {l}
            </Chip>
          ))}
          {labelsChanged && <Changed now={task.labels.join(", ") || t("tasksCard.field.empty")} />}
        </div>
      </header>
      <div className="flex flex-wrap gap-4">
        <div className="flex min-w-0 flex-[2_1_480px] flex-col gap-3">
          <TextSlot title={t("tasksCard.field.description")} value={then.description ?? null} changed={!same(then.description, task.description)} />
          <TextSlot title={t("tasksCard.field.design")} value={then.design ?? null} changed={!same(then.design, task.design)} />
          <TextSlot title={t("tasksCard.field.acceptance")} value={then.acceptance ?? null} changed={!same(then.acceptance, task.acceptance)} />
        </div>
        <div className="flex min-w-[380px] max-w-[640px] flex-[1_1_380px] flex-col gap-3">
          <ThenLinks task={task} then={then} />
          <div className="flex flex-col gap-2" aria-label={t("tasksCard.field.dates")}>
            <DateSlot field="deferUntil" then={then.deferUntil} now={task.deferUntil} withTime={false} />
            <DateSlot field="dueAt" then={then.dueAt} now={task.dueAt} withTime />
          </div>
        </div>
      </div>
    </div>
  );
}

/** No editor is mounted. Fields that differ from now carry a "changed since" chip. */
export function AsOfCard({ code, asOf, active = true }: { code: string; asOf: string; active?: boolean }) {
  return <CardAsOf code={code} asOf={asOf} active={active} />;
}

export function AsOfInspector({ code, asOf, children }: { code: string; asOf: string; children?: ReactNode }) {
  const data = useTaskRead<AsOfCardQuery>(query, { code, at: asOf });
  if (data === undefined) return <InlineStatus busy>{t("tasksFrame.inspector.loading")}</InlineStatus>;
  if (data === null) return <p className="ah-inspector__section">{t("tasksCard.failed", { code })}</p>;
  const task = data.task;
  if (!task) return <p className="ah-inspector__section">{t("tasksFrame.inspector.missing", { code })}</p>;
  const then = task.asOf;
  const status: DisplayStatus | null = then ? fromGql(then.status) : null;
  return (
    <Inspector title={then?.title ?? task.displayId} source={t("tasksCard.asOf.inspector", { at: showMoment(asOf) })}>
      <section className="ah-inspector__section">
        <span className="ah-mono">{task.displayId}</span>
      </section>
      {then && status ? (
        <section className="ah-inspector__section">
          <TaskStatus status={status} deferUntil={then.deferUntil ?? null} />
          <Priority value={then.priority as PriorityLevel} />
        </section>
      ) : (
        <p className="ah-inspector__section">{t("tasksCard.asOf.didNotExist", { code, at: showMoment(asOf) })}</p>
      )}
      {children}
    </Inspector>
  );
}

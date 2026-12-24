import { WriteButton } from "../shell/WriteButton";
import { useEffect, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { commitWrite } from "../shell/readOnly";
import { createOperationDescriptor, getRequest, type IEnvironment } from "relay-runtime";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { fromGql, type Priority as PriorityValue } from "@agentshub/core/tasks/vocab";
import { session, store, useStore } from "../state";
import { projectList, putProject, ScopeBadge, type ProjectItem } from "../shell/ProjectSwitcher";
import { toast } from "../shell/toasts";
import { Inspector, NothingSelected } from "../ui/Inspector";
import { TaskStatus, Priority } from "../ui/TaskStatus";
import { InlineStatus } from "../ui/ui";
import { AsOfInspector } from "./card/AsOfCard";
import { GraphSnippet } from "./card/GraphSnippet";
import { ProvenanceStrip } from "./card/ProvenanceStrip";
import { TaskLabels, TypeMark } from "./taskVisuals";
import type { TaskInspectorConfirmMutation } from "./__generated__/TaskInspectorConfirmMutation.graphql";
import type { TaskInspectorTaskQuery, TaskInspectorTaskQuery$data } from "./__generated__/TaskInspectorTaskQuery.graphql";

export type InspectorSelection = { kind: "task"; code: string } | { kind: "project"; key: string } | null;

export const confirming = store<string | null>(null);

const confirmMutation = graphql`
  mutation TaskInspectorConfirmMutation($id: ID!) {
    confirmProject(id: $id) {
      id
      key
      name
      colourSlot
      work
      confirmed
    }
  }
`;

const taskQuery = graphql`
  query TaskInspectorTaskQuery($code: String!) {
    task(displayId: $code) {
      id
      displayId
      type
      title
      status
      priority
      size
      hours
      labels
      updatedAt
      dueAt
      deferUntil
      blockedReason
      project {
        key
        name
        colourSlot
        work
        confirmed
      }
    }
  }
`;

/** Nothing optimistic (D184): the project list takes the hub's answer. */
export function confirmProject(env: IEnvironment, p: ProjectItem): Promise<void> {
  if (confirming.get() !== null) return Promise.resolve();
  confirming.set(p.id);
  return new Promise<void>((resolve) => {
    const done = () => {
      confirming.set(null);
      resolve();
    };
    commitWrite<TaskInspectorConfirmMutation>(env, {
      mutation: confirmMutation,
      variables: { id: p.id },
      onCompleted: (r, errors) => {
        if (errors?.length) toast({ tone: "error", title: t("tasksFrame.project.confirm"), text: t("tasksFrame.project.confirmFailed", { reason: errors[0]!.message }) });
        else {
          const c = r.confirmProject;
          putProject({ ...c, colourSlot: c.colourSlot ?? null });
          toast({ tone: "success", title: t("tasksFrame.project.confirm"), text: t("tasksFrame.project.confirmedToast", { name: c.name }) });
        }
        done();
      },
      onError: (e) => {
        toast({ tone: "error", title: t("tasksFrame.project.confirm"), text: t("tasksFrame.project.confirmFailed", { reason: e.message }) });
        done();
      },
    });
  });
}

function ProjectSection({ project }: { project: ProjectItem }) {
  const env = useRelayEnvironment();
  const busy = useStore(confirming) === project.id;
  return (
    <Inspector title={project.name}>
      <section className="ah-inspector__section" aria-label={project.confirmed ? project.name : t("tasksFrame.project.section")}>
        <ScopeBadge project={project} />
        {project.confirmed ? (
          project.colourSlot !== null && <p>{t("tasksFrame.project.confirmedNote", { n: project.colourSlot })}</p>
        ) : (
          <>
            <h4>{t("tasksFrame.project.section")}</h4>
            <p>{t("tasksFrame.project.unconfirmedNote")}</p>
            {busy ? (
              <InlineStatus busy>{t("tasksFrame.project.confirming")}</InlineStatus>
            ) : (
              <WriteButton variant="primary" icon="checkmark" onClick={() => void confirmProject(env, project)}>
                {t("tasksFrame.project.confirm")}
              </WriteButton>
            )}
          </>
        )}
      </section>
    </Inspector>
  );
}

type TaskRow = NonNullable<TaskInspectorTaskQuery$data["task"]>;

function TaskSection({ code, asOf }: { code: string; asOf: string | null }) {
  const env = useRelayEnvironment();
  // "failed" is not the same as "does not exist".
  const [task, setTask] = useState<TaskRow | null | undefined | "failed">(undefined);
  // A sign-in after a failed read reads again from the hub.
  const [again, setAgain] = useState(0);
  // Retained in the store while shown, so a live answer or a status change re-renders it.
  useEffect(() => {
    let live = true;
    let sub: { dispose: () => void } | undefined;
    setTask(undefined);
    // The session is watched from before the read is sent, so a sign-in landing while it is out is not lost.
    let failed = false;
    let signedInSinceRead = false;
    let was = session.get();
    const offSession = session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn") {
        if (failed) setAgain((n) => n + 1);
        else signedInSinceRead = true;
      }
      was = now;
    });
    const op = createOperationDescriptor(getRequest(taskQuery), { code });
    const kept = env.retain(op);
    fetchQuery<TaskInspectorTaskQuery>(env, taskQuery, { code }, { fetchPolicy: again > 0 ? "network-only" : "store-or-network" })
      .toPromise()
      .then(
        () => {
          if (!live) return;
          const snap = env.lookup(op.fragment);
          const read = (data: unknown) => setTask((data as TaskInspectorTaskQuery$data | null)?.task ?? null);
          read(snap.data);
          sub = env.subscribe(snap, (next) => live && read(next.data));
        },
        () => {
          if (!live) return;
          failed = true;
          setTask("failed");
          if (signedInSinceRead) setAgain((n) => n + 1);
        },
      );
    return () => {
      live = false;
      offSession();
      sub?.dispose();
      kept.dispose();
    };
  }, [env, code, again]);
  // The graph snippet shows the graph as it is now, so it is not read for a past moment.
  if (asOf !== null)
    return (
      <AsOfInspector code={code} asOf={asOf}>
        <ProvenanceStrip code={code} />
      </AsOfInspector>
    );
  if (task === undefined) return <InlineStatus busy>{t("tasksFrame.inspector.loading")}</InlineStatus>;
  if (task === "failed") return <p className="ah-inspector__section">{t("tasksCard.failed", { code })}</p>;
  if (task === null) return <p className="ah-inspector__section">{t("tasksFrame.inspector.missing", { code })}</p>;
  return (
    <Inspector title={task.title}>
      <div className="ah-inspector__sub">
        <span className="ah-mono">{task.displayId}</span>
        <TaskStatus status={fromGql(task.status)} deferUntil={task.deferUntil ?? null} blockedReason={[...task.blockedReason]} />
        <Priority value={task.priority as PriorityValue} />
      </div>
      <section className="ah-inspector__section" aria-label={t("tasksFrame.inspector.properties")}>
        <h4>{t("tasksFrame.inspector.properties")}</h4>
        <dl className="ah-props">
          <dt>{t("tasksFrame.inspector.type")}</dt>
          <dd>
            <TypeMark type={task.type} word />
          </dd>
          <dt>{t("tasksFrame.inspector.project")}</dt>
          <dd>
            <ScopeBadge project={{ ...task.project, colourSlot: task.project.colourSlot ?? null }} />
          </dd>
          <dt>{t("tasksFrame.inspector.size")}</dt>
          <dd>{[task.size, task.hours != null ? t("tasksFrame.inspector.hours", { hours: task.hours }) : null].filter(Boolean).join(", ") || t("tasksFrame.inspector.notSet")}</dd>
          <dt>{t("tasksFrame.inspector.labels")}</dt>
          <dd>{task.labels.length > 0 ? <TaskLabels labels={task.labels} /> : t("tasksFrame.inspector.notSet")}</dd>
          <dt>{t("tasksFrame.inspector.updated")}</dt>
          <dd className="ah-mono">{formatDateTime(new Date(task.updatedAt))}</dd>
          <dt>{t("tasksFrame.inspector.due")}</dt>
          <dd>
            {task.dueAt ? t("tasksFrame.inspector.dueAt", { date: formatDate(new Date(task.dueAt)) }) : task.deferUntil ? t("tasksFrame.inspector.deferTo", { date: formatDate(new Date(task.deferUntil)) }) : t("tasksFrame.inspector.notSet")}
          </dd>
        </dl>
      </section>
      <ProvenanceStrip code={code} />
      <GraphSnippet code={code} project={task.project.key} />
    </Inspector>
  );
}

export function TaskInspector({ selection, asOf = null }: { selection: InspectorSelection; asOf?: string | null }) {
  const projects = useStore(projectList);
  if (selection?.kind === "project") {
    const project = projects?.items.find((p) => p.key === selection.key);
    if (project) return <ProjectSection project={project} />;
  }
  if (selection?.kind === "task") return <TaskSection code={selection.code} asOf={asOf} />;
  return <NothingSelected hint={t("tasksFrame.inspector.empty")} />;
}

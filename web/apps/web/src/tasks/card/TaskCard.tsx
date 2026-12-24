import { Component, Suspense, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { fetchQuery, graphql, useLazyLoadQuery, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { location$ } from "../../routes";
import { changeBus } from "../../shell/changeBus";
import { session, useStore } from "../../state";
import { Button } from "../../ui/Button";
import { EmptyState } from "../../ui/EmptyState";
import { FieldSlot, Prose } from "../../ui/FieldSlot";
import { InlineStatus } from "../../ui/ui";
import { pressedKey } from "../../ui/shortcut";
import { AddLinkDialog } from "../dialogs/AddLinkDialog";
import { showList } from "../tabs";
import { FooterLine } from "../../ui/ShortcutHints";
import { refuseWriteKey, useWriteLock } from "../../shell/readOnly";
import { formatDateTime } from "@agentshub/core/format/dates";
import type { LiveFeed, TasksPaneProps } from "../TasksScreen";
import type { TaskCardQuery } from "./__generated__/TaskCardQuery.graphql";
import { AsOfCard, AsOfBanner } from "./AsOfCard";
import { Attempt, readOptions } from "./attempt";
import { asOfFromSearch, CardToolbar, type CardSection } from "./AsOfControl";
import { CardHeader } from "./CardHeader";
import { DateFields, TextFieldSlot, type FieldHost } from "./FieldEditors";
import { HistoryTab } from "./HistoryTab";
import { LinksPanel } from "./LinksPanel";
import { NotesThread } from "./NotesThread";
import { provenanceOf } from "./writes";

const cardQuery = graphql`
  query TaskCardQuery($code: String!) {
    task(displayId: $code) {
      id
      rowId
      displayId
      type
      title
      status
      storedStatus
      isBlocked
      priority
      size
      hours
      description
      design
      acceptance
      deferUntil
      dueAt
      externalSystem
      externalId
      claimedBy
      waitingForOwner
      revision
      createdAt
      updatedAt
      blockedReason
      closedReason
      work
      project {
        id
        key
        name
        colourSlot
        work
        confirmed
      }
      stats {
        created {
          at
          agent
          session
        }
        lastChange {
          at
          agent
          session
          account
          model
        }
      }
      links(first: 100) {
        items {
          type
          outgoing
          otherDisplayId
        }
      }
      ...NotesThread_task
      ...LinksPanel_task
    }
  }
`;

/** Keeps the list's address when Tasks is open; the new card does not inherit `asof`. */
export function jumpTarget(code: string): string {
  const [path = "", search = ""] = location$.get().split("?");
  const card = `/tasks/${encodeURIComponent(code)}`;
  if (path !== "/tasks" && !path.startsWith("/tasks/")) return card;
  const q = search.replace(/(^|&)asof=[^&]*/g, "").replace(/^&/, "");
  return q ? `${card}?${q}` : card;
}

/** A key typed inside a dialog or a menu is theirs, with Ctrl too. */
const inOverlay = (el: EventTarget | null) => el instanceof Element && el.closest("[role='dialog'],[role='menu']") !== null;
const typing = (el: EventTarget | null) => (el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName))) || inOverlay(el);
const cardKeys = ["c", "e", "l", "n", "p", "s"] as const;

function CardBody({ code, live, active }: { code: string; live: LiveFeed | null; active: boolean }) {
  const env = useRelayEnvironment();
  const attempt = useContext(Attempt);
  const data = useLazyLoadQuery<TaskCardQuery>(cardQuery, { code }, readOptions(attempt));
  const task = data.task;
  const titleStart = useRef<(() => void) | null>(null);
  const titleEditing = useRef(false);
  const noteFocus = useRef<(() => void) | null>(null);
  const root = useRef<HTMLDivElement>(null);
  const [adding, setAdding] = useState(false);

  // Read without suspending, so open editors keep their drafts.
  const refresh = useCallback(() => {
    fetchQuery<TaskCardQuery>(env, cardQuery, { code }, { fetchPolicy: "network-only" }).subscribe({ error: () => undefined });
  }, [env, code]);

  const ids = useRef({ id: task?.id, rowId: task?.rowId });
  ids.current = { id: task?.id, rowId: task?.rowId };
  useEffect(
    () =>
      changeBus.on((e) => {
        if (e.truncated || (e.entity === "task" && e.entityId === ids.current.rowId)) refresh();
      }),
    [refresh],
  );
  useEffect(() => {
    if (!live) return;
    const offBatch = live.on((b) => {
      if (b.changed.some((c) => c.id === ids.current.id)) refresh();
    });
    const offRefetch = live.onRefetch(refresh);
    return () => {
      offBatch();
      offRefetch();
    };
  }, [live, refresh]);

  useEffect(() => {
    if (!active || !task) return;
    const click = (sel: string) => root.current?.querySelector<HTMLElement>(sel)?.click();
    const onKey = (e: KeyboardEvent) => {
      if (e.defaultPrevented || e.altKey || e.metaKey || inOverlay(e.target)) return;
      const k = pressedKey(e, cardKeys);
      if (e.ctrlKey && e.shiftKey && k === "c") {
        e.preventDefault();
        click("[data-card-id] button");
        return;
      }
      if (e.ctrlKey && !e.shiftKey && k === "l") {
        if (refuseWriteKey(e)) return;
        e.preventDefault();
        setAdding(true);
        return;
      }
      if (e.ctrlKey || e.shiftKey || typing(e.target)) return;
      if (e.key === "Escape") {
        e.preventDefault();
        showList();
      } else if (k !== null && k !== "c" && refuseWriteKey(e)) {
        return;
      } else if (k === "e") {
        e.preventDefault();
        titleStart.current?.();
      } else if (k === "s") {
        e.preventDefault();
        click("[data-card-key='status'] button");
      } else if (k === "p") {
        e.preventDefault();
        click("[data-card-key='priority'] button");
      } else if (k === "n") {
        e.preventDefault();
        noteFocus.current?.();
      } else if (k === "l") {
        e.preventDefault();
        setAdding(true);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active, task]);

  const host: FieldHost | null = useMemo(() => (task ? { taskId: task.id, code: task.displayId, revision: task.revision, by: provenanceOf(task.stats.lastChange) } : null), [task]);
  if (!task || !host) return <EmptyState icon="task" title={t("tasksCard.missing", { code })} />;

  return (
    <div ref={root} className="flex flex-col gap-3 p-3" aria-label={t("tasksCard.label", { code: task.displayId })} role="region">
      <CardHeader task={{ ...task, project: { ...task.project }, origin: [...task.links.items] }} host={host} titleStart={titleStart} titleEditing={titleEditing} />
      <div className="flex flex-wrap gap-4">
        <div className="flex min-w-0 flex-[2_1_480px] flex-col gap-3">
          {task.closedReason && (
            <FieldSlot title={t("tasksCard.field.outcome")} readOnly editing={false} onEdit={() => undefined}>
              <Prose text={task.closedReason} className="max-w-[760px]" />
            </FieldSlot>
          )}
          <TextFieldSlot host={host} field="description" value={task.description ?? null} />
          <TextFieldSlot host={host} field="design" value={task.design ?? null} />
          <TextFieldSlot host={host} field="acceptance" value={task.acceptance ?? null} />
          <NotesThread task={task} focusRef={noteFocus} onAdded={refresh} />
        </div>
        <div className="flex min-w-[380px] max-w-[640px] flex-[1_1_380px] flex-col gap-3">
          <LinksPanel task={task} onAdd={() => setAdding(true)} />
          <DateFields host={host} deferUntil={task.deferUntil ?? null} dueAt={task.dueAt ?? null} />
        </div>
      </div>
      <CardFooter code={task.displayId} revision={task.revision} updatedAt={task.updatedAt} />
      <AddLinkDialog open={adding} onClose={() => setAdding(false)} task={{ id: task.id, revision: task.revision, code: task.displayId }} />
    </div>
  );
}

function CardFooter({ code, revision, updatedAt }: { code: string; revision: number; updatedAt: string }) {
  const lock = useWriteLock();
  const writes = lock.locked === null;
  return (
    <footer className="ah-island__footer sticky bottom-0 -mx-3 -mb-3 mt-auto bg-[var(--bg-island)]">
      <FooterLine
        text={t("tasksCard.footer", { code, n: revision, at: formatDateTime(new Date(updatedAt)) })}
        hints={[
          ...(writes
            ? [
                { keys: "E", label: t("tasksCard.hint.title") },
                { keys: "S", label: t("tasksCard.hint.status") },
                { keys: "P", label: t("tasksCard.hint.priority") },
                { keys: "L", label: t("tasksCard.hint.link") },
                { keys: "N", label: t("tasksCard.hint.note") },
              ]
            : []),
          { keys: "Alt H", label: t("tasksCard.hint.asOf") },
          { keys: "Esc", label: t("tasksCard.hint.back") },
        ]}
      />
    </footer>
  );
}

class CardBoundary extends Component<{ code: string; children: ReactNode }, { error: unknown; attempt: number }> {
  state = { error: null as unknown, attempt: 0 };
  private stop: (() => void) | null = null;
  static getDerivedStateFromError(error: unknown) {
    return { error };
  }
  private retry = () => this.setState((s) => ({ error: null, attempt: s.attempt + 1 }));
  componentDidMount() {
    let was = session.get();
    this.stop = session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn" && this.state.error) this.retry();
      was = now;
    });
  }
  componentWillUnmount() {
    this.stop?.();
  }
  render() {
    if (this.state.error) return <EmptyState icon="exception" title={t("tasksCard.failed", { code: this.props.code })} actions={<Button onClick={this.retry}>{t("common.retry")}</Button>} />;
    return (
      <Attempt.Provider value={this.state.attempt}>
        <div key={this.state.attempt} className="contents">
          {this.props.children}
        </div>
      </Attempt.Provider>
    );
  }
}

/** Once shown, the live card stays mounted but hidden under the as-of view and History, so an editor keeps its
 * draft; hidden, it takes no key. A card opened on a moment never reads the live card. */
function CardFrame({ code, asOf, live, active }: { code: string; asOf: string | null; live: LiveFeed | null; active: boolean }) {
  const [section, setSection] = useState<CardSection>("details");
  const [liveShown, setLiveShown] = useState(asOf === null);
  if (asOf === null && !liveShown) setLiveShown(true);
  const history = section === "history";
  const liveOn = asOf === null && !history;
  return (
    <div className="flex min-w-0 flex-col">
      <CardToolbar code={code} asOf={asOf} section={section} onSection={setSection} active={active} />
      {asOf !== null && history && <AsOfBanner code={code} asOf={asOf} active={active} />}
      {asOf !== null && !history && (
        <CardBoundary key={asOf} code={code}>
          <Suspense fallback={<InlineStatus busy>{t("tasksCard.loading", { code })}</InlineStatus>}>
            <AsOfCard code={code} asOf={asOf} active={active} />
          </Suspense>
        </CardBoundary>
      )}
      {liveShown && (
        <div className={liveOn ? "contents" : "hidden"} aria-hidden={liveOn ? undefined : true}>
          <CardBoundary code={code}>
            <Suspense fallback={liveOn ? <InlineStatus busy>{t("tasksCard.loading", { code })}</InlineStatus> : null}>
              <CardBody code={code} live={live} active={active && liveOn} />
            </Suspense>
          </CardBoundary>
        </div>
      )}
      {history && (
        <CardBoundary code={code}>
          <Suspense fallback={<InlineStatus busy>{t("tasksCard.loading", { code })}</InlineStatus>}>
            <HistoryTab code={code} asOf={asOf} />
          </Suspense>
        </CardBoundary>
      )}
    </div>
  );
}

export function TaskCard({ code, asOf, live = null, active = true }: { code: string; asOf: string | null; live?: LiveFeed | null; active?: boolean }) {
  return <CardFrame key={code} code={code} asOf={asOf} live={live} active={active} />;
}

export function TaskCardPane(p: TasksPaneProps & { code: string }) {
  // The URL speaks for the active card unless it names another one; a hidden tab keeps the moment it had.
  const [path = "", search = ""] = useStore(location$).split("?");
  const other = path.startsWith("/tasks/") && decodeURIComponent(path.slice("/tasks/".length)) !== p.code;
  const held = useRef<string | null>(null);
  if (p.active && !other) held.current = asOfFromSearch(search);
  return <TaskCard code={p.code} asOf={held.current} live={p.live} active={p.active} />;
}

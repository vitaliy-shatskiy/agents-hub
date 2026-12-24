import { Component, Suspense, startTransition, useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent, type ReactNode, type UIEvent } from "react";
import type { MenuEntry } from "../ui/ContextMenu";
import { fetchQuery, graphql, readInlineData, useLazyLoadQuery, usePaginationFragment, useRelayEnvironment } from "react-relay";
import type { OrgScope } from "@agentshub/core/tasks/filter";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime, formatRelative } from "@agentshub/core/format/dates";
import { Button as AriaButton, MenuTrigger, Popover } from "react-aria-components";
import { projectList } from "../shell/ProjectSwitcher";
import { useStore } from "../state";
import { Button } from "../ui/Button";
import { Badge } from "../ui/Chip";
import { MenuBody } from "../ui/ContextMenu";
import { EmptyState } from "../ui/EmptyState";
import { SessionChip, sessionLabel } from "../ui/Note";
import { ProjectBadge } from "../ui/ProjectBadge";
import { Skeleton } from "../ui/Skeleton";
import { ToolWindow } from "../ui/ToolWindow";
import { Icon, InlineStatus } from "../ui/ui";
import type { ActivityFeed_item$data, ActivityFeed_item$key } from "./__generated__/ActivityFeed_item.graphql";
import type { ActivityFeed_page$key } from "./__generated__/ActivityFeed_page.graphql";
import type { ActivityFeedPageQuery } from "./__generated__/ActivityFeedPageQuery.graphql";
import type { ActivityFeedQuery } from "./__generated__/ActivityFeedQuery.graphql";
import type { ActivityFeedSyncQuery } from "./__generated__/ActivityFeedSyncQuery.graphql";
import type { TasksPaneProps } from "./TasksScreen";
import { fieldValue } from "./fieldValue";
import { shortAgent } from "./taskVisuals";

/** The server's page size (`ActivityQueries.MaxActivity`). */
export const activityPage = 50;

const topSlack = 4;
const bottomSlack = 120;
const tickMs = 30_000;
/** A live burst is followed down this many pages to meet the rows already held. */
const gapPages = 4;

const itemFragment = graphql`
  fragment ActivityFeed_item on ActivityItem @inline {
    id
    taskDisplayId
    entry {
      seq
      kind
      op
      text
      cause
      by {
        at
        agent
        session
      }
      changes {
        field
        from
        to
      }
    }
  }
`;

const feedQuery = graphql`
  query ActivityFeedQuery($projects: [String!], $org: OrgScope!, $author: AuthorKind, $first: Int!, $after: String) {
    ...ActivityFeed_page @arguments(projects: $projects, org: $org, author: $author, first: $first, after: $after)
  }
`;

const pageFragment = graphql`
  fragment ActivityFeed_page on Query
  @refetchable(queryName: "ActivityFeedPageQuery")
  @argumentDefinitions(projects: { type: "[String!]" }, org: { type: "OrgScope!" }, author: { type: "AuthorKind" }, first: { type: "Int", defaultValue: 50 }, after: { type: "String" }) {
    activity(projects: $projects, org: $org, author: $author, first: $first, after: $after) @connection(key: "ActivityFeed_activity") {
      edges {
        node {
          ...ActivityFeed_item
        }
      }
    }
  }
`;

/** The newest rows, read outside the connection when the screen's live answers report a change (the feed sends no
 * live request of its own, D14). */
const syncQuery = graphql`
  query ActivityFeedSyncQuery($projects: [String!], $org: OrgScope!, $author: AuthorKind, $first: Int!, $after: String) {
    activity(projects: $projects, org: $org, author: $author, first: $first, after: $after) {
      edges {
        node {
          ...ActivityFeed_item
        }
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
  }
`;

export type Item = ActivityFeed_item$data;

const readItem = (key: ActivityFeed_item$key) => readInlineData(itemFragment, key);
type Author = "all" | "owner" | "agents";

const authorVariable = { all: null, owner: "OWNER", agents: "AGENT" } as const;

const TEXT_LIMIT = 40;
const isLong = (v: string | null | undefined) => v != null && (v.length > TEXT_LIMIT || v.includes("\n"));

/** `DEMO-3 blocks`: a link seen from its target, the other end first. */
const incoming = /^(?:- )?[A-Za-z0-9]+-\d+ /;

/** One line per change, such as "DEMO-142 status open → done". A link to a task outside the list's scope arrives
 * with that id only (D12). */
export function describe(item: Item): string {
  return say(item, "what");
}

/** The same change without the task's id, for the row's second line. */
export function summary(item: Item): string {
  return say(item, "did");
}

function say(item: Item, form: "what" | "did"): string {
  const e = item.entry;
  const id = item.taskDisplayId ?? "?";
  const k = (name: string) => `tasksActivity.${form}.${name}` as "tasksActivity.what.other";
  switch (e.kind) {
    case "note":
      return t(k("note"), { id });
    case "label":
      return t(k("label"), { label: e.text ?? "?", id });
    case "link": {
      const removed = (e.text ?? "").startsWith("- ");
      const link = removed ? (e.text ?? "").slice(2) : (e.text ?? "");
      const from = incoming.test(link);
      return t(k(removed ? (from ? "unlinkIn" : "unlink") : from ? "linkIn" : "link"), { id, link });
    }
    case "readiness": {
      const blocked = e.op === "blocked";
      return e.cause ? t(k(blocked ? "blockedBy" : "unblockedBy"), { id, cause: e.cause }) : t(k(blocked ? "blocked" : "unblocked"), { id });
    }
    case "task": {
      if (e.op === "create") return t(k("created"), { id });
      const [c, ...rest] = e.changes;
      if (!c) return t(k("updated"), { id });
      const [from, to] = [c.from, c.to].map((v) => (v == null ? null : fieldValue(c.field, v))) as [string | null, string | null];
      const line =
        isLong(from) || isLong(to)
          ? t(k("edited"), { id, field: c.field })
          : from !== null && to !== null
            ? t(k("change"), { id, field: c.field, from, to })
            : to !== null
              ? t(k("set"), { id, field: c.field, to })
              : t(k("cleared"), { id, field: c.field });
      return rest.length > 0 ? `${line}, ${t("tasksActivity.what.more", { n: rest.length })}` : line;
    }
    default:
      return t(k("other"), { id, kind: e.kind, op: e.op });
  }
}

const isOwner = (agent: string | null | undefined) => agent === null || agent === "owner";

function useNow(): Date {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const id = setInterval(() => setNow(new Date()), tickMs);
    return () => clearInterval(id);
  }, []);
  return now;
}

export const shortSession = sessionLabel;

const projectKeyOf = (displayId: string | null | undefined) => (displayId ? displayId.slice(0, displayId.lastIndexOf("-")) : "");

function Line({ item, now }: { item: Item; now: Date }) {
  const at = new Date(item.entry.by.at);
  const owner = isOwner(item.entry.by.agent);
  const who = owner ? t("tasksActivity.owner") : item.entry.by.agent!;
  const project = useStore(projectList)?.items.find((x) => x.key === projectKeyOf(item.taskDisplayId));
  const sentence = describe(item);
  // The user's own browser session is no agent session and gets no chip.
  const session = owner ? null : (item.entry.by.session ?? null);
  return (
    <li className="ah-act" data-seq={item.entry.seq}>
      <div className="ah-act__head">
        <span className="ah-secondary">
          <Icon name={owner ? "user" : "agents"} />
        </span>
        <span className="ah-act__who" title={who}>
          {owner ? who : shortAgent(who)}
        </span>
        {session && <SessionChip id={shortSession(session)} full={session} />}
        <time className="ah-secondary ah-act__age" dateTime={at.toISOString()} title={formatDateTime(at)}>
          {formatRelative(at, now)}
        </time>
      </div>
      <div className="ah-act__what" title={sentence}>
        <span className="ah-visually-hidden">{sentence}</span>
        {item.taskDisplayId && (
          <span aria-hidden="true">
            <ProjectBadge color={project?.confirmed ? project.colourSlot : null} code={item.taskDisplayId} unconfirmed={project ? !project.confirmed : undefined} />
          </span>
        )}
        <span className="ah-secondary ah-act__text" aria-hidden="true">
          {summary(item)}
        </span>
      </div>
    </li>
  );
}

interface FeedHead {
  held: number;
  gap: boolean;
  count: number;
  showNew: () => void;
}

interface FeedProps {
  projects: string[] | null;
  org: OrgScope;
  author: Author;
  live: TasksPaneProps["live"];
  /** Bumped on retry: Relay keeps a failed read per key. */
  epoch: number;
  paused: boolean;
  frame: (body: ReactNode, head?: FeedHead) => ReactNode;
}

const reason = (e: unknown) => (e instanceof Error ? e.message : String(e));

/** New events prepend only while the feed is at its top, else they wait behind an "N new" pill. */
function Feed({ projects, org, author, live, epoch, paused, frame }: FeedProps) {
  const env = useRelayEnvironment();
  const vars = useMemo(() => ({ projects, org: org.toUpperCase() as "ALL", author: authorVariable[author], first: activityPage }), [projects, org, author]);
  // `reload` reads from the first page inside the mounted feed (a transition: no skeleton, no remount).
  const [reload, setReload] = useState(0);
  const root = useLazyLoadQuery<ActivityFeedQuery>(feedQuery, vars, { fetchPolicy: "network-only", fetchKey: `${epoch}:${reload}` });
  const { data, loadNext, hasNext, isLoadingNext } = usePaginationFragment<ActivityFeedPageQuery, ActivityFeed_page$key>(pageFragment, root);
  const paged = useMemo(() => data.activity.edges.map((e) => readItem(e.node)), [data]);
  const [moreError, setMoreError] = useState<string | null>(null);
  // Newest first; the first `held` wait behind the pill. `gap`: the newest rows do not join the ones held.
  const [fresh, setFresh] = useState<{ items: Item[]; held: number; gap: boolean }>({ items: [], held: 0, gap: false });
  const resetting = useRef(false);
  const scroller = useRef<HTMLDivElement>(null);
  const atTop = useRef(true);
  const pagedSeqs = useRef(new Set<number>());
  pagedSeqs.current = new Set(paged.map((p) => p.entry.seq));
  const freshSeqs = useRef(new Set<number>());
  // `afterReset`: an answer that came during a reload is looked at once the new first page is in.
  const syncState = useRef({ running: false, again: false, afterReset: false });
  const syncNow = useRef<() => void>(() => undefined);
  const latest = useRef({ vars, paused });
  latest.current = { vars, paused };
  const now = useNow();

  const reloadFeed = useCallback(() => {
    resetting.current = true;
    freshSeqs.current.clear();
    startTransition(() => {
      setFresh({ items: [], held: 0, gap: false });
      setReload((n) => n + 1);
    });
  }, []);

  const read = useCallback((after: string | null) => fetchQuery<ActivityFeedSyncQuery>(env, syncQuery, { ...latest.current.vars, after }, { fetchPolicy: "network-only" }).toPromise(), [env]);

  // The log only grows, so reading the newest page is enough; a bigger burst is followed down by cursor to a held row
  // (at most `gapPages`). One read at a time, later answers coalesce. A replayed answer is no new event.
  useEffect(() => {
    let current = true;
    const sync = async () => {
      const s = syncState.current;
      if (resetting.current) {
        s.afterReset = true;
        return;
      }
      if (s.running) {
        s.again = true;
        return;
      }
      s.running = true;
      try {
        do {
          s.again = false;
          const found: Item[] = [];
          let after: string | null = null;
          let met = false;
          for (let n = 0; n < gapPages; n++) {
            const d = await read(after);
            if (!current || !d) return;
            const rows = d.activity.edges.map((e) => readItem(e.node));
            const isNew = (i: Item) => !pagedSeqs.current.has(i.entry.seq) && !freshSeqs.current.has(i.entry.seq) && !found.some((f) => f.entry.seq === i.entry.seq);
            const news = rows.filter(isNew);
            found.push(...news);
            const holding = pagedSeqs.current.size + freshSeqs.current.size > 0;
            // Done when a held row is on this page (the log is append-only), nothing is held to join, or no older
            // page is left.
            if (news.length < rows.length || !holding || !d.activity.pageInfo.hasNextPage || !d.activity.pageInfo.endCursor) {
              met = true;
              break;
            }
            after = d.activity.pageInfo.endCursor;
          }
          const following = atTop.current && !latest.current.paused;
          if (!met && following) {
            // Rows are missing between the newest and the held ones.
            reloadFeed();
            return;
          }
          if (found.length === 0) continue;
          found.sort((a, b) => b.entry.seq - a.entry.seq);
          for (const i of found) freshSeqs.current.add(i.entry.seq);
          setFresh((prev) => ({ items: [...found, ...prev.items], held: prev.held + (following ? 0 : found.length), gap: prev.gap || !met }));
        } while (s.again && current);
      } catch {
        // A failed read changes nothing: the next live answer looks again.
      } finally {
        s.running = false;
      }
    };
    const off = live.on((b) => {
      if (!b.replay) void sync();
    });
    const offRefetch = live.onRefetch(() => void sync());
    syncNow.current = () => void sync();
    return () => {
      current = false;
      syncNow.current = () => undefined;
      off();
      offRefetch();
    };
  }, [read, live, reloadFeed]);
  // The transition commits only with the new first page. Declared after the live effect, so that one has installed
  // the current `syncNow` first.
  useEffect(() => {
    resetting.current = false;
    if (!syncState.current.afterReset) return;
    syncState.current.afterReset = false;
    syncNow.current();
  }, [reload]);

  const next = useCallback(() => {
    if (!hasNext || isLoadingNext) return;
    loadNext(activityPage, { onComplete: (e) => setMoreError(e ? reason(e) : null) });
  }, [hasNext, isLoadingNext, loadNext]);

  const onScroll = (e: UIEvent<HTMLDivElement>) => {
    const el = e.currentTarget;
    atTop.current = el.scrollTop <= topSlack;
    if (atTop.current && !paused) {
      if (fresh.gap) reloadFeed();
      else setFresh((f) => (f.held === 0 ? f : { ...f, held: 0 }));
    }
    if (el.scrollHeight - el.scrollTop - el.clientHeight <= bottomSlack) next();
  };

  const showNew = () => {
    atTop.current = true;
    if (scroller.current) scroller.current.scrollTop = 0;
    if (fresh.gap) reloadFeed();
    else setFresh((f) => ({ ...f, held: 0 }));
  };

  // At the top a feed with a gap is read again.
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key !== "Home" || !fresh.gap) return;
    e.preventDefault();
    showNew();
  };

  // A live row the first page also holds shows once.
  const shown = [...fresh.items.slice(fresh.held).filter((i) => !pagedSeqs.current.has(i.entry.seq)), ...paged];
  return frame(
    <div className="relative flex h-full min-h-0 flex-1 flex-col">
      <div ref={scroller} className="min-h-0 flex-1 overflow-y-auto" onScroll={onScroll} onKeyDown={onKeyDown} tabIndex={0} role="region" aria-label={t("tasksActivity.feed")}>
        {shown.length === 0 ? (
          <EmptyState icon="activity" title={t("tasksActivity.empty")} />
        ) : (
          <ul className="ah-act-list" aria-label={t("tasksActivity.feed")}>
            {shown.map((item) => (
              <Line key={item.entry.seq} item={item} now={now} />
            ))}
          </ul>
        )}
        {moreError !== null && (
          <div className="p-2">
            <InlineStatus tone="error">{t("tasksActivity.failed", { reason: moreError })}</InlineStatus>
          </div>
        )}
        {hasNext && (
          <div className="flex justify-center p-2">
            <Button small variant="ghost" onClick={next}>
              {t("tasksActivity.older")}
            </Button>
          </div>
        )}
      </div>
    </div>,
    { held: fresh.held, gap: fresh.gap, count: shown.length, showNew },
  );
}

class FeedErrors extends Component<{ retry: () => void; frame: (body: ReactNode) => ReactNode; children: ReactNode }, { error: Error | null }> {
  state = { error: null as Error | null };
  static getDerivedStateFromError(error: Error) {
    return { error };
  }
  render() {
    const { error } = this.state;
    if (!error) return this.props.children;
    return this.props.frame(
      <div className="flex flex-col items-start gap-2 p-2">
        <InlineStatus tone="error">{t("tasksActivity.failed", { reason: error.message })}</InlineStatus>
        <Button
          small
          onClick={() => {
            this.setState({ error: null });
            this.props.retry();
          }}
        >
          {t("tasksActivity.retry")}
        </Button>
      </div>,
    );
  }
}

function AuthorFilter({ author, onAuthor }: { author: Author; onAuthor: (a: Author) => void }) {
  const [open, setOpen] = useState(false);
  const label = t("tasksActivity.filter.button");
  const items: MenuEntry[] = (["all", "owner", "agents"] as const).map((id) => ({ id, label: t(`tasksActivity.filter.${id}`), checked: id === author }));
  return (
    <MenuTrigger isOpen={open} onOpenChange={setOpen}>
      <AriaButton className="ah-btn ah-btn--ghost ah-btn--icon" aria-label={label} data-activity-filter={author}>
        <Icon name="filter" />
      </AriaButton>
      <Popover className="ah-overlay" placement="bottom end" offset={4}>
        <MenuBody
          items={items}
          label={t("tasksActivity.filter.label")}
          mode="radio"
          oneClick
          onPick={(entry) => {
            setOpen(false);
            onAuthor(entry.id as Author);
          }}
        />
      </Popover>
    </MenuTrigger>
  );
}

/** The screen's one live request tells it when to look; it never sends its own (D14). */
export function ActivityFeed({ filter, live, scopeName, onClose }: Pick<TasksPaneProps, "filter" | "live"> & { scopeName?: string; onClose?: () => void }) {
  const [author, setAuthor] = useState<Author>("all");
  const [epoch, setEpoch] = useState(0);
  const [paused, setPaused] = useState(false);
  const projects = filter.projects && filter.projects.length > 0 ? filter.projects : null;
  const scope = `${projects?.join(",") ?? ""}|${filter.org}`;
  const retry = useCallback(() => setEpoch((n) => n + 1), []);
  const pauseLabel = t(paused ? "tasksActivity.resume" : "tasksActivity.pause");
  const frame = (body: ReactNode, head?: FeedHead) => (
    <ToolWindow
      title={t("tasksFrame.activity")}
      ruled
      collapsible={!!onClose}
      collapsed={false}
      onCollapse={(c) => c && onClose?.()}
      actions={
        <>
          {head && head.held > 0 && (
            <button type="button" className="ah-act__new" title={t("tasksActivity.newPill.title")} onClick={head.showNew}>
              <Badge variant="new">{t(head.gap ? "tasksActivity.newPillGap" : "tasksActivity.newPill", { n: head.held })}</Badge>
            </button>
          )}
          <AuthorFilter author={author} onAuthor={setAuthor} />
          <button
            type="button"
            className="ah-btn ah-btn--ghost ah-btn--icon"
            aria-label={pauseLabel}
            title={pauseLabel}
            aria-pressed={paused}
            onClick={() => {
              if (paused) head?.showNew();
              setPaused(!paused);
            }}
          >
            <Icon name={paused ? "play" : "pause"} />
          </button>
        </>
      }
      footer={
        <div className="ah-secondary" data-activity-footer="">
          {t(projects ? "tasksActivity.footer.scope" : "tasksActivity.footer.all", { n: Math.max(activityPage, head?.count ?? 0), scope: scopeName || (projects ?? []).join(", ") })}
        </div>
      }
    >
      {body}
    </ToolWindow>
  );
  return (
    <FeedErrors key={`${scope}|${author}|${epoch}`} retry={retry} frame={frame}>
      <Suspense fallback={frame(<Skeleton variant="text" rows={5} delay={300} label={t("tasksActivity.loading")} />)}>
        <Feed projects={projects} org={filter.org} author={author} live={live} epoch={epoch} paused={paused} frame={frame} />
      </Suspense>
    </FeedErrors>
  );
}

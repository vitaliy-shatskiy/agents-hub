import { WriteInboxCard } from "../shell/WriteButton";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime } from "@agentshub/core/format/dates";
import type { Priority } from "@agentshub/core/tasks/vocab";
import { store, useStore } from "../state";
import { publishWaiting } from "../shell/WaitingCounter";
import { Button } from "../ui/Button";
import { Inspector } from "../ui/Inspector";
import { plainText } from "@agentshub/core/text/plain";
import { Prose } from "../ui/FieldSlot";
import { InlineStatus } from "../ui/ui";
import { ToolWindow } from "../ui/ToolWindow";
import { AnswerDialog, type AnswerTarget, type BlockedTask } from "./dialogs/AnswerDialog";
import { useOnSignIn } from "./afterSignIn";
import { openTask } from "./tabs";
import { shortSession } from "./ActivityFeed";
import type { TasksPaneProps } from "./TasksScreen";
import type { WaitingIslandQuery, WaitingIslandQuery$data } from "./__generated__/WaitingIslandQuery.graphql";

export const waitingPage = 50;

/** Setting it clears the list's selection, and a list selection clears it. */
export const waitingSelection = store<AnswerTarget | null>(null);

/** As ReadinessCalculator: `blocks` and `conditional-blocks` make their To task wait on the From task; `waits-for`
 * the reverse. */
const blocksOther = (l: { type: string; outgoing: boolean }) => (l.outgoing && (l.type === "blocks" || l.type === "conditional-blocks")) || (!l.outgoing && l.type === "waits-for");

const query = graphql`
  query WaitingIslandQuery($projects: [String!], $org: OrgScope!, $first: Int!, $after: String) {
    waitingForMe(projects: $projects, org: $org, first: $first, after: $after) {
      totalCount
      pageInfo {
        hasNextPage
        endCursor
      }
      edges {
        node {
          since
          question
          contextNote
          askedBy {
            agent
            session
          }
          task {
            id
            displayId
            title
            priority
            revision
            work
            project {
              key
              colourSlot
            }
            links(first: 100) {
              items {
                type
                outgoing
                readiness
                otherDisplayId
                other {
                  title
                }
              }
            }
          }
        }
      }
    }
  }
`;

type Edge = WaitingIslandQuery$data["waitingForMe"]["edges"][number]["node"];

interface Card extends AnswerTarget {
  color: number | null;
  work: boolean;
  priority: Priority;
  since: string;
  askedBy: string;
  askedKind: "owner" | "agent";
  session: string | null;
  sessionFull: string | null;
}

function toCard(n: Edge): Card {
  const who = n.askedBy.agent ?? n.askedBy.session;
  return {
    id: n.task.id,
    code: n.task.displayId,
    title: n.task.title,
    revision: n.task.revision,
    question: n.question ?? null,
    contextNote: n.contextNote ?? null,
    blocks: n.task.links.items.filter(blocksOther).map((l): BlockedTask => ({ code: l.otherDisplayId, title: l.other?.title ?? null })),
    color: n.task.project.colourSlot ?? null,
    work: n.task.work,
    priority: n.task.priority as Priority,
    since: formatDateTime(new Date(n.since)),
    askedBy: n.askedBy.agent === "owner" ? t("tasksWaiting.askedByYou") : (who ?? t("tasksWaiting.askedByUnknown")),
    askedKind: n.askedBy.agent === "owner" ? "owner" : "agent",
    session: n.askedBy.agent !== null && n.askedBy.agent !== "owner" && n.askedBy.session ? shortSession(n.askedBy.session) : null,
    sessionFull: n.askedBy.agent !== null && n.askedBy.agent !== "owner" ? (n.askedBy.session ?? null) : null,
  };
}

const asTarget = ({ id, code, title, revision, question, contextNote, blocks }: Card): AnswerTarget => ({ id, code, title, revision, question, contextNote, blocks });

interface Loaded {
  cards: Card[];
  total: number;
  more: string | null;
}

export function WaitingDetail() {
  const c = useStore(waitingSelection);
  if (!c) return null;
  return (
    <Inspector title={c.title} source={t("tasksWaiting.from")}>
      <section className="ah-inspector__section" aria-label={t("tasksWaiting.detail.question")}>
        <h4>{t("tasksWaiting.detail.question")}</h4>
        {c.question ? <Prose text={c.question} /> : <p className="text-text-secondary">{t("tasksWaiting.detail.noQuestion")}</p>}
      </section>
      {c.contextNote && (
        <section className="ah-inspector__section" aria-label={t("tasksWaiting.detail.context")}>
          <h4>{t("tasksWaiting.detail.context")}</h4>
          <Prose text={c.contextNote} />
        </section>
      )}
      <section className="ah-inspector__section" aria-label={t("tasksWaiting.detail.blocks")}>
        <h4>{t("tasksWaiting.detail.blocks")}</h4>
        {c.blocks.length === 0 ? (
          <p className="text-text-secondary">{t("tasksWaiting.detail.blocksNone")}</p>
        ) : (
          <ul>
            {c.blocks.map((b) => (
              <li key={b.code}>
                <span className="ah-mono">{b.code}</span> {b.title}
              </li>
            ))}
          </ul>
        )}
      </section>
    </Inspector>
  );
}

/** Most urgent first, then oldest (the hub's order). Reads again when a shown task changes or the waiting count
 * differs (D14). */
export function WaitingIsland(p: TasksPaneProps & { startCollapsed?: boolean }) {
  const env = useRelayEnvironment();
  const { url, setUrl, live } = p;
  const scope = useMemo(() => ({ projects: url.filter.projects, org: url.filter.org }), [url.filter.projects?.join(","), url.filter.org]);
  const [data, setData] = useState<Loaded | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [paging, setPaging] = useState(false);
  const [open, setOpen] = useState<boolean | null>(p.startCollapsed ? false : null);
  const [answering, setAnswering] = useState<AnswerTarget | null>(null);
  // A live answer's waiting count, shown while the list is read again.
  const [liveTotal, setLiveTotal] = useState<number | null>(null);
  const selected = useStore(waitingSelection);

  const latest = useRef({ data, url, setUrl, failed });
  latest.current = { data, url, setUrl, failed };
  const generation = useRef(0);

  const variables = useCallback((after: string | null) => ({ projects: scope.projects && scope.projects.length > 0 ? scope.projects : null, org: scope.org.toUpperCase() as "ALL", first: waitingPage, after }), [scope]);
  const read = useCallback((after: string | null) => fetchQuery<WaitingIslandQuery>(env, query, variables(after), { fetchPolicy: "network-only" }).toPromise(), [env, variables]);

  /** Reads again from the top, as far down as the user had opened it. */
  const reload = useCallback(
    async (upTo = waitingPage) => {
      const gen = ++generation.current;
      try {
        const cards: Card[] = [];
        let after: string | null = null;
        let total = 0;
        let more: string | null = null;
        do {
          const d = await read(after);
          if (gen !== generation.current) return;
          const c = d?.waitingForMe;
          if (!c) throw new Error(t("tasksWaiting.readEmpty"));
          total = c.totalCount;
          cards.push(...c.edges.map((e) => toCard(e.node)));
          more = c.pageInfo.hasNextPage ? (c.pageInfo.endCursor ?? null) : null;
          after = more;
        } while (after !== null && cards.length < upTo);
        publishWaiting(scope, total);
        setFailed(null);
        setLiveTotal(null);
        setData({ cards, total, more });
        const sel = waitingSelection.get();
        if (sel) {
          const now = cards.find((x) => x.id === sel.id);
          waitingSelection.set(now ? asTarget(now) : null);
        }
      } catch (e) {
        if (gen === generation.current) setFailed(e instanceof Error ? e.message : String(e));
      }
    },
    [read, scope],
  );

  // The old scope's list is not shown meanwhile.
  useEffect(() => {
    setData(null);
    setLiveTotal(null);
    void reload();
    return () => void generation.current++;
  }, [reload]);

  useEffect(
    () =>
      live.on((b) => {
        const cur = latest.current.data;
        if (!cur) return;
        const recount = b.counts.waiting !== cur.total;
        if (recount) setLiveTotal(b.counts.waiting);
        if (recount || b.changed.some((c) => cur.cards.some((x) => x.id === c.id))) void reload(cur.cards.length);
      }),
    [live, reload],
  );
  useEffect(() => live.onRefetch(() => void reload(latest.current.data?.cards.length)), [live, reload]);
  // A read refused behind the expired banner is repeated after the sign-in.
  useOnSignIn(() => {
    if (latest.current.failed !== null || latest.current.data === null) void reload(latest.current.data?.cards.length);
  });

  useEffect(() => {
    if (url.selected !== null) waitingSelection.set(null);
  }, [url.selected]);
  useEffect(() => () => waitingSelection.set(null), []);

  const showMore = async () => {
    const cur = latest.current.data;
    if (!cur?.more || paging) return;
    const gen = generation.current;
    setPaging(true);
    try {
      const d = await read(cur.more);
      const c = d?.waitingForMe;
      if (!c || gen !== generation.current) return;
      const seen = new Set(cur.cards.map((x) => x.id));
      setData({ cards: [...cur.cards, ...c.edges.map((e) => toCard(e.node)).filter((x) => !seen.has(x.id))], total: c.totalCount, more: c.pageInfo.hasNextPage ? (c.pageInfo.endCursor ?? null) : null });
      publishWaiting(scope, c.totalCount);
    } catch (e) {
      setFailed(e instanceof Error ? e.message : String(e));
    } finally {
      setPaging(false);
    }
  };

  const select = (c: Card) => {
    waitingSelection.set(asTarget(c));
    if (latest.current.url.selected !== null) latest.current.setUrl({ ...latest.current.url, selected: null }, true);
  };

  const empty = data !== null && data.total === 0;
  const collapsed = failed === null && (data === null || empty || open === false);
  const left = data && data.more ? Math.min(waitingPage, data.total - data.cards.length) : 0;
  const total = data ? (liveTotal ?? data.total) : undefined;

  return (
    <>
      <ToolWindow
        title={t("tasksWaiting.title")}
        icon="user-hourglass"
        tone={total ? "warning" : undefined}
        count={total}
        ruled
        collapsible
        collapsed={collapsed}
        onCollapse={(c) => setOpen(!c)}
        summary={empty ? t("tasksWaiting.empty") : total ? t(total === 1 ? "tasksWaiting.summaryOne" : "tasksWaiting.summary", { n: total }) : undefined}
      >
        {failed !== null && (
          <div className="ah-inspector__section">
            <InlineStatus tone="error">{t("tasksWaiting.failed", { reason: failed })}</InlineStatus>
            <Button onClick={() => void reload(latest.current.data?.cards.length)}>{t("common.retry")}</Button>
          </div>
        )}
        {data?.cards.map((c) => (
          <WriteInboxCard
            key={c.id}
            code={c.code}
            color={c.color}
            work={c.work}
            priority={c.priority}
            since={c.since}
            title={c.title}
            // A preview prints the question as plain words; the inspector renders the Markdown.
            question={c.question === null ? null : plainText(c.question)}
            askedBy={c.askedBy}
            askedKind={c.askedKind}
            session={c.session}
            sessionFull={c.sessionFull}
            selected={selected?.id === c.id}
            active={selected?.id === c.id}
            onSelect={() => select(c)}
            onOpen={() => openTask(c.code)}
            onAnswer={() => setAnswering(asTarget(c))}
          />
        ))}
        {left > 0 && <div className="ah-inspector__section">{paging ? <InlineStatus busy>{t("tasksWaiting.loading")}</InlineStatus> : <Button onClick={() => void showMore()}>{t("tasksWaiting.more", { n: left })}</Button>}</div>}
      </ToolWindow>
      <AnswerDialog
        target={answering}
        onClose={() => setAnswering(null)}
        onAnswered={() => {
          setAnswering(null);
          void reload(latest.current.data?.cards.length);
        }}
      />
    </>
  );
}

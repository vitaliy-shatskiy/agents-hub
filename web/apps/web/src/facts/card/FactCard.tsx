import { Component, Suspense, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { fetchQuery, graphql, useFragment, useLazyLoadQuery, useRelayEnvironment } from "react-relay";
import type { FactsFilter } from "@agentshub/core/facts/filter";
import { t } from "@agentshub/core/i18n/t";
import { location$ } from "../../routes";
import { changeBus } from "../../shell/changeBus";
import { projectList } from "../../shell/ProjectSwitcher";
import { refuseWriteKey } from "../../shell/readOnly";
import { session, useStore } from "../../state";
import { Attempt, readOptions } from "../../tasks/card/attempt";
import { setAsOf } from "../../tasks/card/AsOfControl";
import { AsOfControl } from "../../ui/AsOfControl";
import { Button } from "../../ui/Button";
import { EmptyState } from "../../ui/EmptyState";
import { TabBar } from "../../ui/TabBar";
import { InlineStatus } from "../../ui/ui";
import { pressedKey } from "../../ui/shortcut";
import type { FactsLiveFeed, FactsPaneProps } from "../FactsScreen";
import { RetireDialog } from "../dialogs/RetireDialog";
import { SupersedeDialog } from "../dialogs/SupersedeDialog";
import type { FactCardQuery } from "./__generated__/FactCardQuery.graphql";
import type { FactCardToolbarQuery, FactCardToolbarQuery$data } from "./__generated__/FactCardToolbarQuery.graphql";
import type { FactCard_fact$key } from "./__generated__/FactCard_fact.graphql";
import { AsOfBanner } from "../../tasks/card/AsOfCard";
import { FactAsOfCard } from "./FactAsOfCard";
import { FactBanners, readOnlyOf, type FactLock } from "./FactBanners";
import { FactHistoryTab } from "./FactHistoryTab";
import { FactHeader, FactWays } from "./FactHeader";
import { FactDetails, FactText } from "./FactText";
import { StaleSlot } from "./StaleSlot";
import { closedOut, lastBy, successorIn, wordsOf, type FactScope } from "./useFactEdit";

/** Writes answer with it, so the card updates in place. */
export const factCardFragment = graphql`
  fragment FactCard_fact on Fact {
    id
    rowId
    displayId
    type
    kind
    text
    why
    howToApply
    orgName
    work
    project {
      key
      name
      colourSlot
      work
      confirmed
    }
    validFrom
    validTo
    verifiedAt
    freshness
    staleReasons
    needsCheck
    checkId
    owner
    fileOwnedPath
    revision
    retireReason
    cards(first: 50) {
      id
      slug
      realPath
    }
    cardCount
    chain(cap: 20) {
      older {
        id
        displayId
        text
      }
      newer {
        id
        displayId
        text
        validTo
      }
      capped
    }
    conflict {
      id
      rowId
      hubText
      fileText
      notice
      detectedAt
      revision
      choices
      kind
      card {
        id
        slug
        realPath
      }
    }
    lastChange: history(first: 1) {
      edges {
        node {
          seq
          op
          changes {
            field
          }
          by {
            at
            agent
            session
            account
            model
          }
        }
      }
    }
  }
`;

const cardQuery = graphql`
  query FactCardQuery($displayId: String!, $scope: FactScopeInput!) {
    fact(displayId: $displayId, scope: $scope) {
      id
      rowId
      ...FactCard_fact
    }
  }
`;

const toolbarQuery = graphql`
  query FactCardToolbarQuery($displayId: String!, $scope: FactScopeInput!) {
    fact(displayId: $displayId, scope: $scope) {
      id
      rowId
      validFrom
      history(first: 20) {
        totalCount
        edges {
          node {
            seq
            by {
              at
              agent
            }
          }
        }
      }
    }
  }
`;

export function scopeInput(s: FactsFilter["scope"]): FactScope {
  return s.project ? { project: s.project } : s.org ? { org: s.org } : {};
}

const inOverlay = (el: EventTarget | null) => el instanceof Element && el.closest("[role='dialog'],[role='menu']") !== null;
const typing = (el: EventTarget | null) => (el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName))) || inOverlay(el);

function useWorkScope(scope: FactScope): boolean | null {
  const projects = useStore(projectList);
  if (!scope.project) return false;
  const p = projects?.items.find((x) => x.key === scope.project);
  return p ? p.work : null;
}

export type CardSection = "details" | "history";

function FactBody({ fact: key, scope, live, active, onRead }: { fact: FactCard_fact$key; scope: FactScope; live: FactsLiveFeed | null; active: boolean; onRead: () => void }) {
  const fact = useFragment(factCardFragment, key);
  const root = useRef<HTMLDivElement>(null);
  const editStart = useRef<(() => void) | null>(null);
  const [retiring, setRetiring] = useState(false);
  const [superseding, setSuperseding] = useState(false);
  const [line, setLine] = useState<{ tone: "warning" | "error" | "success"; text: string } | null>(null);
  const workScope = useWorkScope(scope);
  const lock = readOnlyOf(fact, scope, workScope);
  // The server refuses edits of a retired or reworded fact.
  const closed = fact.validTo != null || fact.freshness === "RETIRED";
  const successor = successorIn(fact);
  const actionLock: FactLock = lock ?? (closed ? { kind: "retired", why: successor ? t("facts.card.supersededTip", { id: fact.displayId, next: successor.displayId }) : t("facts.card.retiredTip", { id: fact.displayId }) } : null);
  const words = wordsOf(fact);
  const by = lastBy(fact);

  const ids = useRef({ id: fact.id, rowId: fact.rowId });
  ids.current = { id: fact.id, rowId: fact.rowId };
  useEffect(
    () =>
      changeBus.on((e) => {
        if (e.truncated || (e.entity === "fact" && e.entityId === ids.current.rowId)) onRead();
      }),
    [onRead],
  );
  useEffect(() => {
    if (!live) return;
    const off = live.on((changed) => {
      if (changed.some((c) => c.id === ids.current.id)) onRead();
    });
    const offRefetch = live.onRefetch(onRead);
    return () => {
      off();
      offRefetch();
    };
  }, [live, onRead]);

  useEffect(() => {
    if (!active) return;
    const click = (sel: string) => root.current?.querySelector<HTMLElement>(sel)?.click();
    const onKey = (e: KeyboardEvent) => {
      if (e.defaultPrevented || e.altKey || e.metaKey || inOverlay(e.target)) return;
      const k = pressedKey(e, ["c", "e", "m"]);
      if (e.ctrlKey && e.shiftKey && k === "c") {
        e.preventDefault();
        click("[data-card-id]");
        return;
      }
      if (e.ctrlKey || e.shiftKey || typing(e.target)) return;
      if (k === "e") {
        if (refuseWriteKey(e)) return; // The editor would open hidden and hold the tab.
        e.preventDefault();
        if (actionLock === null) editStart.current?.();
      } else if (k === "c") {
        e.preventDefault();
        click("[data-fact-action='check'] button");
      } else if (k === "m") {
        e.preventDefault();
        click("[data-fact-action='verify'] button");
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active, actionLock]);

  const stale = fact.freshness === "CHECK";
  const actions = { edit: () => editStart.current?.(), supersede: () => setSuperseding(true), retire: () => setRetiring(true) };
  return (
    <div ref={root} className="flex flex-col gap-3 p-3" role="region" aria-label={t("facts.card.label", { id: fact.displayId })}>
      <FactHeader fact={fact} scope={scope} lock={actionLock} line={line} setLine={setLine} actions={actions} primaryVerify={!stale} />
      <FactBanners fact={fact} scope={scope} workScope={workScope} />
      {stale && <StaleSlot displayId={fact.displayId} scope={scope} staleReasons={fact.staleReasons} lock={lock} ways={<FactWays fact={fact} scope={scope} lock={actionLock} setLine={setLine} actions={actions} />} />}
      <div className="flex flex-wrap gap-4">
        <div className="flex min-w-0 flex-[2_1_480px] flex-col gap-3">
          <FactText fact={fact} words={words} by={by} scope={scope} lock={lock} startRef={editStart} />
        </div>
        <div className="flex min-w-[320px] max-w-[640px] flex-[1_1_320px] flex-col gap-3">
          <FactDetails fact={fact} />
        </div>
      </div>
      <RetireDialog
        open={retiring}
        onClose={() => setRetiring(false)}
        fact={{ id: fact.id, displayId: fact.displayId, revision: fact.revision, words, cards: fact.cards.map((c) => c.slug), closed: closedOut(fact), successor: successor?.displayId ?? null, by: by.who }}
        scope={scope}
        onChanged={(text) => setLine({ tone: "warning", text })}
      />
      <SupersedeDialog open={superseding} onClose={() => setSuperseding(false)} fact={{ id: fact.id, displayId: fact.displayId, revision: fact.revision, words, feedback: fact.type === "FEEDBACK" }} scope={scope} />
    </div>
  );
}

function CardBody({ displayId, scope, live, active }: { displayId: string; scope: FactScope; live: FactsLiveFeed | null; active: boolean }) {
  const env = useRelayEnvironment();
  const attempt = useContext(Attempt);
  const vars = useMemo(() => ({ displayId, scope }), [displayId, scope]);
  const data = useLazyLoadQuery<FactCardQuery>(cardQuery, vars, readOptions(attempt));
  // Read without suspending, so an open editor keeps its draft.
  const refresh = useCallback(() => {
    fetchQuery<FactCardQuery>(env, cardQuery, vars, { fetchPolicy: "network-only" }).subscribe({ error: () => undefined });
  }, [env, vars]);
  if (!data.fact) return <EmptyState icon="bookmark" title={t("facts.card.missing", { id: displayId })} />;
  return <FactBody fact={data.fact} scope={scope} live={live} active={active} onRead={refresh} />;
}

export class FactBoundary extends Component<{ displayId: string; children: ReactNode }, { error: unknown; attempt: number }> {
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
    if (this.state.error) return <EmptyState icon="exception" title={t("facts.card.failed", { id: this.props.displayId })} actions={<Button onClick={this.retry}>{t("common.retry")}</Button>} />;
    return (
      <Attempt.Provider value={this.state.attempt}>
        <div key={this.state.attempt} className="contents">
          {this.props.children}
        </div>
      </Attempt.Provider>
    );
  }
}

function FactAsOf({ displayId, scope, asOf, active }: { displayId: string; scope: FactScope; asOf: string | null; active: boolean }) {
  const env = useRelayEnvironment();
  const [fact, setFact] = useState<FactCardToolbarQuery$data["fact"] | null>(null);
  const rowId = useRef<number | null>(null);
  useEffect(() => {
    let live = true;
    const read = (fetchPolicy: "store-or-network" | "network-only") =>
      fetchQuery<FactCardToolbarQuery>(env, toolbarQuery, { displayId, scope }, { fetchPolicy }).subscribe({
        next: (d) => {
          if (!live) return;
          rowId.current = d.fact?.rowId ?? null;
          setFact(d.fact ?? null);
        },
        error: () => undefined,
      });
    const first = read("store-or-network");
    const off = changeBus.on((e) => {
      if (e.truncated || (e.entity === "fact" && e.entityId === rowId.current)) read("network-only");
    });
    return () => {
      live = false;
      first.unsubscribe();
      off();
    };
  }, [env, displayId, scope]);
  const versions = useMemo(() => (fact?.history.edges ?? []).map((e) => ({ seq: e.node.seq, at: e.node.by.at, label: e.node.by.agent ?? "owner" })), [fact]);
  return <AsOfControl at={asOf} versions={versions} createdAt={fact?.validFrom ?? null} recordLabel={displayId} onChange={setAsOf} active={active} olderNotLoaded={fact != null && fact.history.edges.length < fact.history.totalCount} />;
}

function FactToolbar({ displayId, scope, asOf, section, onSection, active }: { displayId: string; scope: FactScope; asOf: string | null; section: CardSection; onSection: (s: CardSection) => void; active: boolean }) {
  return (
    <div className="ah-island__header ah-island__header--ruled sticky top-0" style={{ background: "var(--bg-island)", zIndex: 1 }}>
      <TabBar
        label={t("facts.card.tabs")}
        tabs={[
          { id: "details", label: t("facts.card.details") },
          { id: "history", label: t("facts.card.history") },
        ]}
        active={section}
        onSelect={(id) => onSection(id as CardSection)}
      />
      <div className="ml-auto">
        <FactAsOf displayId={displayId} scope={scope} asOf={asOf} active={active} />
      </div>
    </div>
  );
}

function CardFrame({ displayId, scope, asOf, live, active }: { displayId: string; scope: FactScope; asOf: string | null; live: FactsLiveFeed | null; active: boolean }) {
  const [section, setSection] = useState<CardSection>("details");
  const [liveShown, setLiveShown] = useState(asOf === null);
  if (asOf === null && !liveShown) setLiveShown(true);
  const history = section === "history";
  const liveOn = asOf === null && !history;
  const loading = <InlineStatus busy>{t("facts.card.loading", { id: displayId })}</InlineStatus>;
  return (
    <div className="flex min-w-0 flex-col">
      <FactToolbar displayId={displayId} scope={scope} asOf={asOf} section={section} onSection={setSection} active={active} />
      {asOf !== null && history && <AsOfBanner code={displayId} asOf={asOf} active={active} />}
      {asOf !== null && !history && (
        <FactBoundary key={asOf} displayId={displayId}>
          <Suspense fallback={loading}>
            <FactAsOfCard displayId={displayId} scope={scope} asOf={asOf} active={active} />
          </Suspense>
        </FactBoundary>
      )}
      {liveShown && (
        <div className={liveOn ? "contents" : "hidden"} aria-hidden={liveOn ? undefined : true}>
          <FactBoundary displayId={displayId}>
            <Suspense fallback={liveOn ? loading : null}>
              <CardBody displayId={displayId} scope={scope} live={live} active={active && liveOn} />
            </Suspense>
          </FactBoundary>
        </div>
      )}
      {history && (
        <FactBoundary displayId={displayId}>
          <Suspense fallback={loading}>
            <FactHistoryTab displayId={displayId} scope={scope} asOf={asOf} />
          </Suspense>
        </FactBoundary>
      )}
    </div>
  );
}

/** The live card stays mounted but hidden under the as-of view and History, so an open editor keeps its draft. */
export function FactCard({ displayId, scope, asOf, live = null, active = true }: { displayId: string; scope: FactsFilter["scope"]; asOf: string | null; live?: FactsLiveFeed | null; active?: boolean }) {
  const { project, org } = scope;
  const input = useMemo(() => scopeInput({ project, org }), [project, org]);
  return <CardFrame key={`${displayId}|${JSON.stringify(input)}`} displayId={displayId} scope={input} asOf={asOf} live={live} active={active} />;
}

/** `?asof=` is the active card's moment; a hidden tab keeps the one it had. */
export function FactCardPane(p: FactsPaneProps & { displayId: string }) {
  const [path = ""] = useStore(location$).split("?");
  const other = path.startsWith("/facts/") && decodeURIComponent(path.slice("/facts/".length)) !== p.displayId;
  const held = useRef<string | null>(null);
  if (p.active && !other) held.current = p.url.asof;
  const asOf = p.active && !other ? p.url.asof : held.current;
  return <FactCard displayId={p.displayId} scope={p.filter.scope} asOf={asOf} live={p.live} active={p.active} />;
}

import { WriteButton } from "../shell/WriteButton";
import { useEffect, useMemo, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { verifyCardFile } from "@agentshub/core/facts/fileView";
import { toFactFilterInput } from "@agentshub/core/facts/filter";
import { t } from "@agentshub/core/i18n/t";
import { session } from "../state";
import { commit, reasonOf } from "../tasks/BulkBar";
import { Button } from "../ui/Button";
import { CodeBlock } from "../ui/CodeBlock";
import { Chip } from "../ui/Chip";
import { DataTable, type Column } from "../ui/DataTable";
import { EmptyState } from "../ui/EmptyState";
import { FieldSlot } from "../ui/FieldSlot";
import { Inspector } from "../ui/Inspector";
import { ProgressBar } from "../ui/ProgressBar";
import { Skeleton } from "../ui/Skeleton";
import { InlineStatus } from "../ui/ui";
import { MergeDialog, type MergePair } from "./dialogs/MergeDialog";
import type { FactsPaneProps } from "./FactsScreen";
import { directoriesTab, factTabs, importTab, openCard, openPlace } from "./tabs";
import type { ImportReviewCardsQuery } from "./__generated__/ImportReviewCardsQuery.graphql";
import type { ImportReviewFileQuery } from "./__generated__/ImportReviewFileQuery.graphql";
import type { ImportReviewKeepMutation } from "./__generated__/ImportReviewKeepMutation.graphql";
import type { ImportReviewQuery, ImportReviewQuery$data } from "./__generated__/ImportReviewQuery.graphql";

const reviewQuery = graphql`
  query ImportReviewQuery($scope: FactScopeInput!) {
    importReview(scope: $scope) {
      sourceLines
      linesLanded
      unresolvedCount
      unresolved {
        kind
        card
        line
        detail
      }
      similarCount
      similar {
        score
        merge {
          action
          subject
        }
        a {
          id
          rowId
          displayId
          text
        }
        b {
          id
          rowId
          displayId
          text
        }
      }
      vectorsUsed
      switched
      directories
    }
  }
`;

const keepMutation = graphql`
  mutation ImportReviewKeepMutation($a: ID!, $b: ID!) {
    keepSimilarPair(a: $a, b: $b)
  }
`;

const cardsQuery = graphql`
  query ImportReviewCardsQuery($scope: FactScopeInput!) {
    memoryCards(scope: $scope) {
      totalCount
      items {
        id
        realPath
      }
    }
  }
`;

const fileQuery = graphql`
  query ImportReviewFileQuery($card: ID!, $scope: FactScopeInput!) {
    cardFile(card: $card, scope: $scope) {
      bytesBase64
      sha256
      tooLarge
      missing
      unreadable
    }
  }
`;

type Review = ImportReviewQuery$data["importReview"];
type Item = Review["unresolved"][number];
type Pair = Review["similar"][number];
type Scope = { project?: string; org?: string };

const spaced = (n: number) => String(n).replace(/\B(?=(\d{3})+(?!\d))/g, " ");
const countOf = (shown: number, total: number) => (total > shown ? t("facts.import.countOf", { shown: spaced(shown), total: spaced(total) }) : spaced(total));
/** Keyed by content, never by position, so a refetch that shifts the rows keeps the pick (a repeated text takes a
 * `#n` suffix). */
function itemKeys(items: readonly Item[]): string[] {
  const seen = new Map<string, number>();
  return items.map((i) => {
    const base = `${i.kind}|${i.card}|${i.line ?? ""}`;
    const n = seen.get(base) ?? 0;
    seen.set(base, n + 1);
    return n === 0 ? base : `${base}#${n}`;
  });
}
/** The hub compares paths as SQLite NOCASE does: the 26 ASCII letters only. */
const asciiLower = (s: string) => s.replace(/[A-Z]/g, (c) => c.toLowerCase());
const typing = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);
const pairKey = (p: Pair) => `${p.a.id}|${p.b.id}`;
const context = 3;
const cardCap = 500;

/** The card is found by its path, and the file is shown only when its bytes hash to the server's SHA-256. */
function ItemContext({ item, scope, onCard }: { item: Item; scope: Scope; onCard: (id: string | null) => void }) {
  const env = useRelayEnvironment();
  type Shown = { text: string; start: number } | { note: string };
  const [shown, setShown] = useState<Shown | "loading">("loading");
  const [again, setAgain] = useState(0);
  const failed = shown !== "loading" && "note" in shown && shown.note === t("facts.import.context.failed");
  const cb = useRef(onCard);
  cb.current = onCard;

  // A read refused behind the expired banner is repeated after the sign-in.
  useEffect(() => {
    if (!failed) return;
    let was = session.get();
    return session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn") setAgain((n) => n + 1);
      was = now;
    });
  }, [failed]);

  useEffect(() => {
    let live = true;
    const say = (s: Shown) => live && setShown(s);
    setShown("loading");
    cb.current(null);
    (async () => {
      const cards = await fetchQuery<ImportReviewCardsQuery>(env, cardsQuery, { scope }, { fetchPolicy: "store-or-network" }).toPromise();
      const want = asciiLower(item.card);
      const card = cards?.memoryCards.items.find((c) => asciiLower(c.realPath) === want);
      if (!live) return;
      if (card) cb.current(card.id);
      // An item with no line is reported as such first: a linked card is no reason to call it missing.
      const line = item.line ?? null;
      if (line === null) return say({ note: t("facts.import.context.noLine") });
      if (!card) return say({ note: t((cards?.memoryCards.totalCount ?? 0) > cardCap ? "facts.import.context.noCardCapped" : "facts.import.context.noCard") });
      const read = await fetchQuery<ImportReviewFileQuery>(env, fileQuery, { card: card.id, scope }, { fetchPolicy: "network-only" }).toPromise();
      const file = read?.cardFile;
      if (!live) return;
      if (!file) return say({ note: t("facts.import.context.failed") });
      if (file.missing) return say({ note: t("facts.import.context.missing") });
      if (file.unreadable) return say({ note: t("facts.import.context.unreadable", { reason: file.unreadable }) });
      if (file.tooLarge) return say({ note: t("facts.import.context.tooLarge") });
      if (file.bytesBase64 == null || file.sha256 == null) return say({ note: t("facts.import.context.failed") });
      const checked = await verifyCardFile(file.bytesBase64, file.sha256);
      if (!live) return;
      if (!checked.ok) return say({ note: t("facts.import.context.hash") });
      if (checked.file.text === null) return say({ note: t("facts.import.context.notUtf8") });
      const start = Math.max(1, line - context);
      say({ text: checked.file.lines.slice(start - 1, line + context).join("\n"), start });
    })().catch(() => say({ note: t("facts.import.context.failed") }));
    return () => {
      live = false;
    };
  }, [env, item.kind, item.card, item.line, scope, again]);

  if (shown === "loading") return <InlineStatus busy>{t("facts.import.context.loading")}</InlineStatus>;
  if ("note" in shown) return <p>{shown.note}</p>;
  return <CodeBlock code={shown.text} lang="text" wrap lineNumbers copy={false} startLine={shown.start} highlight={item.line == null ? [] : [item.line]} />;
}

function ItemInspector({ item, scope }: { item: Item; scope: Scope }) {
  const [card, setCard] = useState<string | null>(null);
  return (
    <Inspector
      title={t("facts.import.inspector.item", { kind: item.kind })}
      footer={
        card !== null && (
          <Button icon="file" onClick={() => openCard(card, "file")}>
            {t("facts.import.inspector.openFile")}
          </Button>
        )
      }
    >
      <section className="ah-inspector__section">
        <dl className="ah-facts__fields">
          <dt>{t("facts.import.inspector.card")}</dt>
          <dd className="ah-mono">{item.card}</dd>
          <dt>{t("facts.import.inspector.line")}</dt>
          <dd className="ah-mono">{item.line ?? t("facts.import.inspector.noLine")}</dd>
          <dt>{t("facts.import.inspector.detail")}</dt>
          <dd>{item.detail}</dd>
        </dl>
      </section>
      <section className="ah-inspector__section" aria-label={t("facts.import.inspector.context")}>
        <h4>{t("facts.import.inspector.context")}</h4>
        <ItemContext item={item} scope={scope} onCard={setCard} />
      </section>
    </Inspector>
  );
}

function PairActions({ pair, busy, onMerge, onKeep, small }: { pair: Pair; busy: boolean; onMerge: (p: Pair) => void; onKeep: (p: Pair) => void; small?: boolean }) {
  return (
    <span className="inline-flex items-center gap-1">
      <WriteButton small={small} variant="primary" icon="permission" disabled={busy} onClick={() => onMerge(pair)}>
        {t("facts.import.merge")}
      </WriteButton>
      <WriteButton small={small} disabled={busy} onClick={() => onKeep(pair)}>
        <span title={t("facts.import.keepTitle")}>{t("facts.import.keep")}</span>
      </WriteButton>
    </span>
  );
}

/** Merge asks a fresh passkey for the pair's own target; Keep needs none (it writes no fact). */
export function ImportReview({ filter, active, live }: FactsPaneProps) {
  const env = useRelayEnvironment();
  const scope = useMemo<Scope>(() => toFactFilterInput(filter).scope as Scope, [filter.scope.project, filter.scope.org]);
  // Data belongs to the scope it was read for: another scope never shows it.
  const scopeKey = JSON.stringify(scope);
  const [read, setRead] = useState<{ key: string; value: Review | "failed"; stale?: boolean } | undefined>(undefined);
  const review = read?.key === scopeKey ? read.value : undefined;
  const stale = read?.key === scopeKey && read.stale === true;
  const [pickedRaw, setPicked] = useState<{ scope: string; kind: "item" | "pair"; key: string } | null>(null);
  const picked = pickedRaw?.scope === scopeKey ? pickedRaw : null;
  const [merging, setMerging] = useState<Pair | null>(null);
  // A status line is shown only in the scope that wrote it.
  const [saidRaw, setSaid] = useState<{ scope: string; tone: "success" | "error"; text: string } | null>(null);
  const said = saidRaw?.scope === scopeKey ? saidRaw : null;
  const scopeNow = useRef(scopeKey);
  scopeNow.current = scopeKey;
  const [keeping, setKeeping] = useState(false);
  // Reads are coalesced: one runs and at most one waits, so the newest is never lost. A hidden tab is marked stale
  // and reads once when shown.
  const reader = useRef<() => void>(() => undefined);
  const hiddenStale = useRef(false);
  const activeNow = useRef(active);
  activeNow.current = active;
  const refetch = () => reader.current();
  useEffect(() => {
    setMerging(null);
  }, [scopeKey]);
  useEffect(() => live.onRefetch(() => reader.current()), [live]);

  const was = useRef(active);
  useEffect(() => {
    if (active && (!was.current || hiddenStale.current)) {
      hiddenStale.current = false;
      reader.current();
    }
    was.current = active;
  }, [active]);

  const failed = review === "failed" || stale;
  useEffect(() => {
    if (!failed) return;
    let before = session.get();
    return session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && before !== "signedIn") refetch();
      before = now;
    });
  }, [failed]);

  useEffect(() => {
    let alive = true;
    let running = false;
    let queued = false;
    const readNow = () => {
      if (!alive) return;
      if (!activeNow.current) {
        hiddenStale.current = true;
        return;
      }
      if (running) {
        queued = true;
        return;
      }
      running = true;
      const fail = () => {
        if (alive) setRead((r) => (r && r.key === scopeKey && r.value !== "failed" ? { ...r, stale: true } : { key: scopeKey, value: "failed" }));
      };
      fetchQuery<ImportReviewQuery>(env, reviewQuery, { scope }, { fetchPolicy: "network-only" })
        .toPromise()
        .then((d) => {
          if (!alive) return;
          if (d) setRead({ key: scopeKey, value: d.importReview });
          else fail();
        }, fail)
        .finally(() => {
          running = false;
          if (queued) {
            queued = false;
            readNow();
          }
        });
    };
    reader.current = readNow;
    readNow();
    return () => {
      alive = false;
      reader.current = () => undefined;
    };
  }, [env, scope, scopeKey]);

  const from = useRef(false);
  useEffect(() => {
    const off = factTabs.subscribe(() => {
      if (factTabs.get().active !== directoriesTab) from.current = false;
    });
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || !from.current || e.defaultPrevented || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || typing(e.target)) return;
      if (factTabs.get().active !== directoriesTab || session.get() === "expired") return;
      if (document.querySelector('[role="dialog"]')) return;
      from.current = false;
      openPlace(importTab);
    };
    window.addEventListener("keydown", onKey);
    return () => {
      off();
      window.removeEventListener("keydown", onKey);
    };
  }, []);
  const toDirectories = () => {
    from.current = true;
    openPlace(directoriesTab);
  };

  const keep = (p: Pair) => {
    if (keeping) return;
    const from = scopeKey;
    setKeeping(true);
    setSaid(null);
    commit<ImportReviewKeepMutation>(env, keepMutation, { a: p.a.id, b: p.b.id }).then(
      () => {
        setKeeping(false);
        if (from === scopeNow.current) refetch();
      },
      (e: unknown) => {
        setKeeping(false);
        setSaid({ scope: from, tone: "error", text: t("facts.import.keepFailed", { reason: reasonOf(e) }) });
      },
    );
  };

  if (review === undefined) return <Skeleton variant="text" label={t("facts.import.loading")} delay={300} />;
  if (review === "failed") return <EmptyState icon="exception" title={t("facts.import.failed")} actions={<Button onClick={() => (setRead(undefined), refetch())}>{t("common.retry")}</Button>} />;
  if (review.sourceLines === 0 && review.unresolvedCount === 0 && review.similarCount === 0)
    return (
      <EmptyState
        icon="import"
        title={t("facts.import.empty")}
        actions={
          <Button variant="primary" icon="import" onClick={toDirectories}>
            {t("facts.import.import")}
          </Button>
        }
      >
        {t("facts.import.emptyText")}
      </EmptyState>
    );

  const items = [...review.unresolved];
  const pairs = [...review.similar];
  const keys = itemKeys(items);
  const keyOf = new Map(items.map((x, i) => [x, keys[i]!]));
  const pickedItem = picked?.kind === "item" ? items[keys.indexOf(picked.key)] : undefined;
  const pickedPair = picked?.kind === "pair" ? pairs.find((x) => pairKey(x) === picked.key) : undefined;

  const itemColumns: Column<Item>[] = [
    { key: "kind", label: t("facts.import.col.kind"), width: 100, render: (r) => <Chip variant="tag">{r.kind}</Chip> },
    { key: "card", label: t("facts.import.col.card"), kind: "mono", width: 240, render: (r) => r.card },
    { key: "line", label: t("facts.import.col.line"), kind: "num", width: 64, render: (r) => r.line ?? "" },
    { key: "detail", label: t("facts.import.col.detail"), grow: true, render: (r) => r.detail },
  ];
  const pairColumns: Column<Pair>[] = [
    {
      key: "facts",
      label: t("facts.import.col.facts"),
      grow: true,
      render: (p) => (
        <>
          <span className="block truncate" title={p.a.text}>
            {p.a.text}
          </span>
          <span className="block truncate" title={p.b.text}>
            {p.b.text}
          </span>
        </>
      ),
    },
    { key: "score", label: t("facts.import.col.score"), kind: "num", width: 64, render: (p) => p.score.toFixed(2) },
    { key: "actions", label: t("facts.import.col.actions"), width: 170, always: true, render: (p) => <PairActions small pair={p} busy={keeping} onMerge={setMerging} onKeep={keep} /> },
  ];

  const mergePair: MergePair | null = merging;
  return (
    <div className="flex h-full min-h-0 flex-col gap-3 p-2">
      <div className="flex flex-wrap items-end gap-3">
        <div className="min-w-0 flex-1">
          <ProgressBar value={review.sourceLines > 0 ? review.linesLanded / review.sourceLines : 1} label={t("facts.import.coverage", { landed: spaced(review.linesLanded), total: spaced(review.sourceLines) })} />
        </div>
        <span className="text-text-secondary">{t("facts.dir.switched", { switched: review.switched, total: review.directories })}</span>
        <Button icon="folder" onClick={toDirectories}>
          {t("facts.import.switchDirectories")}
        </Button>
      </div>
      {stale && <InlineStatus tone="error">{t("facts.import.refreshFailed")}</InlineStatus>}
      {said && <InlineStatus tone={said.tone}>{said.text}</InlineStatus>}
      <div className="flex min-h-0 flex-1 gap-3">
        <div className="flex min-w-0 flex-1 flex-col gap-3 overflow-auto">
          <FieldSlot title={t("facts.import.unresolved")} note={countOf(items.length, review.unresolvedCount)} readOnly editing={false} onEdit={() => undefined}>
            {items.length === 0 ? (
              <p className="text-text-secondary">{t("facts.import.noUnresolved")}</p>
            ) : (
              <DataTable
                label={t("facts.import.unresolved")}
                layoutKey="facts.import.unresolved"
                columns={itemColumns}
                rows={items}
                rowKey={(r) => keyOf.get(r)!}
                selectedId={picked?.kind === "item" ? picked.key : null}
                onSelect={(key) => setPicked({ scope: scopeKey, kind: "item", key })}
                onOpen={() => undefined}
                active={active}
              />
            )}
          </FieldSlot>
        </div>
        <div className="flex min-w-0 flex-1 flex-col gap-3 overflow-auto">
          <FieldSlot title={t("facts.import.pairs")} note={countOf(pairs.length, review.similarCount)} readOnly editing={false} onEdit={() => undefined}>
            {pairs.length === 0 ? (
              <p className="text-text-secondary">{t(review.vectorsUsed ? "facts.import.noPairs" : "facts.import.vectorsOff")}</p>
            ) : (
              <DataTable
                label={t("facts.import.pairs")}
                layoutKey="facts.import.pairs"
                columns={pairColumns}
                rows={pairs}
                rowKey={pairKey}
                selectedId={picked?.kind === "pair" ? picked.key : null}
                onSelect={(key) => setPicked({ scope: scopeKey, kind: "pair", key })}
                onOpen={() => undefined}
                active={active}
                lines={2}
              />
            )}
          </FieldSlot>
        </div>
        <div className="w-[340px] flex-none overflow-auto">
          {pickedItem ? (
            <ItemInspector key={picked!.key} item={pickedItem} scope={scope} />
          ) : pickedPair ? (
            <Inspector title={t("facts.import.inspector.pair", { a: pickedPair.a.displayId, b: pickedPair.b.displayId })} footer={<PairActions pair={pickedPair} busy={keeping} onMerge={setMerging} onKeep={keep} />}>
              <section className="ah-inspector__section">
                <dl className="ah-facts__fields">
                  <dt>{t("facts.import.inspector.score")}</dt>
                  <dd className="ah-mono">{pickedPair.score.toFixed(2)}</dd>
                </dl>
              </section>
              {[pickedPair.a, pickedPair.b].map((f) => (
                <section key={f.id} className="ah-inspector__section" aria-label={f.displayId}>
                  <h4 className="ah-mono">{f.displayId}</h4>
                  <p className="ah-facts__text">{f.text}</p>
                </section>
              ))}
            </Inspector>
          ) : (
            <p className="ah-inspector__section text-text-secondary">{t("facts.import.inspector.empty")}</p>
          )}
        </div>
      </div>
      {mergePair && (
        <MergeDialog
          pair={mergePair}
          onClose={() => setMerging(null)}
          onMerged={(kept) => {
            setMerging(null);
            if (scopeKey !== scopeNow.current) return; // The scope changed under the merge: its outcome is not this scope's.
            setPicked(null);
            setSaid({ scope: scopeKey, tone: "success", text: t("facts.import.merged", { id: kept }) });
            refetch();
          }}
        />
      )}
    </div>
  );
}

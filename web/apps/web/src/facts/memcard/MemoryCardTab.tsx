import { useEffect, useMemo, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { toFactFilterInput } from "@agentshub/core/facts/filter";
import { t } from "@agentshub/core/i18n/t";
import { useWriteLock } from "../../shell/readOnly";
import { commit, reasonOf } from "../../tasks/BulkBar";
import { SegmentedControl } from "../../ui/SegmentedControl";
import { Banner, InlineStatus } from "../../ui/ui";
import { pressedKey } from "../../ui/shortcut";
import type { FactsPaneProps } from "../FactsScreen";
import { openCard } from "../tabs";
import { CardFactsView } from "./CardFactsView";
import { CardFileView } from "./CardFileView";
import type { MemoryCardTabConflictsQuery, MemoryCardTabConflictsQuery$data } from "./__generated__/MemoryCardTabConflictsQuery.graphql";
import type { MemoryCardTabReviewedMutation } from "./__generated__/MemoryCardTabReviewedMutation.graphql";

const conflictsQuery = graphql`
  query MemoryCardTabConflictsQuery($scope: FactScopeInput!) {
    memoryConflicts(scope: $scope) {
      id
      kind
      notice
      revision
      card {
        id
      }
    }
  }
`;

const reviewedMutation = graphql`
  mutation MemoryCardTabReviewedMutation($id: ID!, $revision: Long!) {
    resolveConflict(id: $id, keep: FILE, revision: $revision) {
      notWritten
      fact {
        id
      }
    }
  }
`;

type View = "facts" | "file";
type Notice = MemoryCardTabConflictsQuery$data["memoryConflicts"][number];

const typing = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role=dialog]") !== null);

/** A content-kept notice (D149) stays above both views until "Mark reviewed" closes it. */
export function MemoryCardTab(props: FactsPaneProps & { cardId: string; view: View | null }) {
  const { cardId, view, url, setUrl, active, live } = props;
  const env = useRelayEnvironment();
  // In a read-only session a click gives one info toast and sends nothing.
  const lock = useWriteLock();
  const [shown, setShown] = useState<View>(view ?? "facts");
  useEffect(() => {
    if (view) setShown(view);
  }, [view]);

  const choose = (v: View) => {
    setShown(v);
    openCard(cardId, v);
    setUrl({ ...url, view: v }, true);
  };
  const chooseRef = useRef(choose);
  chooseRef.current = choose;
  const shownRef = useRef(shown);
  shownRef.current = shown;
  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => {
      if (pressedKey(e, ["f"]) === null || e.ctrlKey || e.altKey || e.metaKey || e.defaultPrevented || typing(e.target)) return;
      e.preventDefault();
      chooseRef.current(shownRef.current === "facts" ? "file" : "facts");
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [active]);

  const scopeKey = JSON.stringify(toFactFilterInput(url.filter).scope);
  const scope = useMemo(() => JSON.parse(scopeKey) as { project?: string; org?: string }, [scopeKey]);
  const [notices, setNotices] = useState<readonly Notice[]>([]);
  const [closed, setClosed] = useState<ReadonlySet<string>>(new Set());
  const [error, setError] = useState<string | null>(null);
  const [again, setAgain] = useState(0);
  useEffect(() => {
    let on = true;
    fetchQuery<MemoryCardTabConflictsQuery>(env, conflictsQuery, { scope }, { fetchPolicy: "network-only" })
      .toPromise()
      .then(
        (d) => on && d && setNotices(d.memoryConflicts.filter((c) => c.card.id === cardId && c.kind === "content-kept")),
        () => undefined, // A failed write shows the notice again on the next read.
      );
    return () => {
      on = false;
    };
  }, [env, scope, cardId, again]);
  useEffect(() => {
    const off = live.on((changed) => changed.length > 0 && setAgain((n) => n + 1));
    const offAll = live.onRefetch(() => setAgain((n) => n + 1));
    return () => {
      off();
      offAll();
    };
  }, [live]);

  const review = (n: Notice) => {
    if (lock.locked) return lock.tried();
    setError(null);
    commit<MemoryCardTabReviewedMutation>(env, reviewedMutation, { id: n.id, revision: n.revision }).then(
      () => setClosed((s) => new Set([...s, n.id])),
      (e) => setError(t("facts.memcard.reviewFailed", { reason: reasonOf(e) })),
    );
  };

  return (
    <div className="flex min-h-0 flex-col gap-2">
      <div className="px-3 pt-2">
        <SegmentedControl<View>
          label={t("facts.memcard.views")}
          items={[
            { id: "facts", label: t("facts.memcard.viewFacts"), kbd: "F" },
            { id: "file", label: t("facts.memcard.viewFile"), kbd: "F" },
          ]}
          value={shown}
          onChange={choose}
        />
      </div>
      {notices
        .filter((n) => !closed.has(n.id))
        .map((n) => (
          <Banner key={n.id} tone="info" actions={[{ label: t("facts.memcard.reviewed"), onClick: () => review(n) }]}>
            {n.notice}
          </Banner>
        ))}
      {error && <InlineStatus tone="error">{error}</InlineStatus>}
      {shown === "facts" ? <CardFactsView {...props} cardId={cardId} /> : <CardFileView {...props} />}
    </div>
  );
}

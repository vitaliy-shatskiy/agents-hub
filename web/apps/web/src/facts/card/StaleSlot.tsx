import { useEffect, useState, type ReactNode } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { toast } from "../../shell/toasts";
import { showMoment } from "../../ui/AsOfControl";
import { DiffHunk } from "../../ui/DiffHunk";
import { Banner, InlineStatus } from "../../ui/ui";
import type { StaleSlotQuery, StaleSlotQuery$data } from "./__generated__/StaleSlotQuery.graphql";
import type { FactLock } from "./FactBanners";
import type { FactScope } from "./useFactEdit";

const query = graphql`
  query StaleSlotQuery($displayId: String!, $scope: FactScopeInput!) {
    fact(displayId: $displayId, scope: $scope) {
      id
      sourceChanges {
        path
        repository
        since
        commits {
          hash
          author
          at
          subject
        }
        commitsTotal
        hunks {
          header
          text
          lines
          matched
          collapsed
          position
        }
        uncommitted {
          header
          text
          lines
          matched
          collapsed
          position
        }
        diffLines
        hunksTotal
        diffCut
        terms
        problem
      }
    }
  }
`;

type Change = NonNullable<StaleSlotQuery$data["fact"]>["sourceChanges"][number];
type Hunk = Change["hunks"][number];

/** The range is the header's new-file side. */
export function hunkView(h: Pick<Hunk, "header" | "text">) {
  const m = /^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@/.exec(h.header);
  const from = m ? Number(m[1]) : 0;
  const n = m && m[2] !== undefined ? Number(m[2]) : 1;
  const range = n <= 1 ? t("facts.stale.line", { n: from }) : t("facts.stale.range", { from, to: from + n - 1 });
  const lines = h.text.split("\n").filter((l, i, all) => !(i === 0 && l.startsWith("@@")) && !(i === all.length - 1 && l === "") && !l.startsWith("\\"));
  const marks: Record<number, "added" | "removed"> = {};
  let added = 0;
  let removed = 0;
  lines.forEach((l, i) => {
    if (l.startsWith("+")) {
      added++;
      marks[i + 1] = "added";
    } else if (l.startsWith("-")) {
      removed++;
      marks[i + 1] = "removed";
    }
  });
  return { range, added, removed, code: lines.join("\n"), marks };
}

function Hunks({ hunks, keyOf, isOpen, toggle }: { hunks: readonly Hunk[]; keyOf: (h: Hunk) => string; isOpen: (h: Hunk) => boolean; toggle: (h: Hunk) => void }) {
  return (
    <div className="flex flex-col gap-1">
      {hunks.map((h) => {
        const v = hunkView(h);
        return <DiffHunk key={keyOf(h)} range={v.range} added={v.added} removed={v.removed} terms={[...h.matched]} open={isOpen(h)} onToggle={() => toggle(h)} code={v.code} marks={v.marks} />;
      })}
    </div>
  );
}

function CitedFile({ change }: { change: Change }) {
  const terms = change.terms;
  const all = [...change.hunks, ...change.uncommitted];
  const noMatch = terms.length > 0 && all.length > 0 && all.every((h) => h.matched.length === 0);
  const [open, setOpen] = useState<Record<string, boolean>>({});
  const keyOf = (part: string) => (h: Hunk) => `${part}:${h.position}`;
  const isOpen = (part: string) => (h: Hunk) => open[keyOf(part)(h)] ?? (!noMatch && !h.collapsed);
  const toggle = (part: string) => (h: Hunk) => setOpen((o) => ({ ...o, [keyOf(part)(h)]: !isOpen(part)(h) }));
  const copy = (hash: string) => {
    void navigator.clipboard?.writeText(hash);
    toast({ tone: "success", title: t("common.copied"), text: t("facts.card.copied", { id: hash }) });
  };
  return (
    <section className="flex flex-col gap-2" aria-label={change.path}>
      <h4 className="ah-mono">{change.path}</h4>
      {change.problem ? (
        <InlineStatus tone="info">{change.problem}</InlineStatus>
      ) : (
        <>
          {change.commits.length === 0 ? (
            <p className="ah-secondary">{t("facts.stale.noCommits")}</p>
          ) : (
            <ul className="flex flex-col gap-1">
              {change.commits.map((c) => (
                <li key={c.hash} className="flex flex-wrap items-center gap-2">
                  <button type="button" className="ah-link ah-mono" aria-label={t("facts.stale.copyHash", { hash: c.hash.slice(0, 7) })} onClick={() => copy(c.hash)}>
                    {c.hash.slice(0, 7)}
                  </button>
                  <span>{c.author}</span>
                  <span className="ah-mono ah-secondary">{showMoment(c.at)}</span>
                  <span>{c.subject}</span>
                </li>
              ))}
            </ul>
          )}
          {change.commitsTotal > change.commits.length && <p className="ah-secondary">{t("facts.stale.commitsCut", { shown: change.commits.length, total: change.commitsTotal })}</p>}
          <p className="ah-secondary">{terms.length > 0 ? t("facts.stale.ranked", { terms: terms.join(", ") }) : t("facts.stale.gitOrder")}</p>
          {noMatch && <InlineStatus tone="warning">{t("facts.stale.noMatch", { terms: terms.join(", ") })}</InlineStatus>}
          <Hunks hunks={change.hunks} keyOf={keyOf("c")} isOpen={isOpen("c")} toggle={toggle("c")} />
          <p className="ah-secondary">{t("facts.stale.caps")}</p>
          {change.diffCut && <p className="ah-secondary">{t("facts.stale.diffCut", { lines: change.diffLines, hunks: change.hunksTotal })}</p>}
          {change.uncommitted.length > 0 && (
            <>
              <h4>{t("facts.stale.uncommitted")}</h4>
              <Hunks hunks={change.uncommitted} keyOf={keyOf("u")} isOpen={isOpen("u")} toggle={toggle("u")} />
            </>
          )}
        </>
      )}
    </section>
  );
}

/** Its one `sourceChanges` request goes out when the slot is shown, never for the list. */
export function StaleSlot({ displayId, scope, staleReasons, ways }: { displayId: string; scope: FactScope; staleReasons: readonly string[]; lock: FactLock; ways: ReactNode }) {
  const env = useRelayEnvironment();
  const [changes, setChanges] = useState<readonly Change[] | null | "failed">(null);
  useEffect(() => {
    let live = true;
    const sub = fetchQuery<StaleSlotQuery>(env, query, { displayId, scope }, { fetchPolicy: "network-only" }).subscribe({
      next: (d) => live && setChanges(d.fact?.sourceChanges ?? []),
      error: () => live && setChanges("failed"),
    });
    return () => {
      live = false;
      sub.unsubscribe();
    };
  }, [env, displayId, scope]);
  return (
    <>
      <Banner tone="warning">
        <p>{t("facts.card.staleBanner")}</p>
        {staleReasons.map((r) => (
          <p key={r}>{r}</p>
        ))}
      </Banner>
      <section className="ah-slot" aria-label={t("facts.stale.title")}>
        <div className="ah-slot__head">
          <h4 className="ah-slot__title">{t("facts.stale.title")}</h4>
          <span className="ah-slot__rule" />
        </div>
        {changes === null && <InlineStatus busy>{t("facts.stale.loading")}</InlineStatus>}
        {changes === "failed" && <InlineStatus tone="error">{t("facts.stale.failed")}</InlineStatus>}
        {Array.isArray(changes) && changes.length === 0 && (
          <div className="flex flex-col gap-1">
            <p className="ah-secondary">{t("facts.stale.checkOnly")}</p>
            {staleReasons.map((r) => (
              <p key={r}>{r}</p>
            ))}
          </div>
        )}
        {changes !== null && changes !== "failed" && changes.map((c) => <CitedFile key={c.path} change={c} />)}
        <div className="ah-slot__foot">{ways}</div>
      </section>
    </>
  );
}

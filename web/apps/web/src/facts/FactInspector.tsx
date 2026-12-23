import { useEffect, useRef, useState, type ReactNode } from "react";
import { fetchQuery, graphql, useFragment, useRelayEnvironment } from "react-relay";
import { createOperationDescriptor, getRequest } from "relay-runtime";
import { parseFactsUrl, toFactFilterInput } from "@agentshub/core/facts/filter";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { location$ } from "../routes";
import { session, useStore } from "../state";
import { Chip } from "../ui/Chip";
import { Prose } from "../ui/FieldSlot";
import { Freshness, type FreshnessState } from "../ui/Freshness";
import { Inspector, NothingSelected } from "../ui/Inspector";
import { ProjectBadge, WorkMarker } from "../ui/ProjectBadge";
import { Icon, InlineStatus } from "../ui/ui";
import { CopyButton, PathText } from "../ui/OpenButton";
import type { IconName } from "@agentshub/core/icons";
import type { FactInspectorQuery, FactInspectorQuery$data } from "./__generated__/FactInspectorQuery.graphql";
import type { FactInspector_fact$key } from "./__generated__/FactInspector_fact.graphql";

/** The live query spreads it too, so a changed fact updates in place. */
export const factInspectorFragment = graphql`
  fragment FactInspector_fact on Fact {
    id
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
    source {
      kind
      ref
    }
    verifiedAt
    freshness
    staleReasons
    needsCheck
    checkId
    owner
    fileOwnedPath
    cardCount
    cards(first: 5) {
      id
      slug
    }
    retireReason
  }
`;

const factQuery = graphql`
  query FactInspectorQuery($displayId: String!, $scope: FactScopeInput!) {
    fact(displayId: $displayId, scope: $scope) {
      id
      ...FactInspector_fact
    }
  }
`;

type Scope = { project?: string; org?: string };

function sourceKind(kind: string): { icon: IconName; word: string } {
  const k = kind.toLowerCase();
  if (k === "file" || k === "file-line" || k === "path") return { icon: "file", word: t("facts.inspector.kind.file") };
  if (k === "commit") return { icon: "commit", word: t("facts.inspector.kind.commit") };
  if (k === "url" || k === "page" || k === "web") return { icon: "link", word: t("facts.inspector.kind.url") };
  if (k === "card" || k === "memory-card") return { icon: "bookmark", word: t("facts.inspector.kind.card") };
  if (k === "session") return { icon: "terminal", word: t("facts.inspector.kind.session") };
  return { icon: "file", word: kind };
}

export function SourceBlock({ kind, refText }: { kind: string; refText: string | null }) {
  const { icon, word } = sourceKind(kind);
  const url = refText !== null && /^[a-z][a-z0-9+.-]*:\/\//i.test(refText);
  const m = refText !== null && !url ? /^(.*):(\d+(?:-\d+)?)$/.exec(refText) : null;
  return (
    <section className="ah-inspector__section ah-facts__sourceblock" aria-label={t("facts.inspector.source")}>
      <h4 className="ah-rule-title">{t("facts.inspector.source")}</h4>
      <span className="ah-facts__sourcekind">
        <Icon name={icon} />
        <span>{word}</span>
      </span>
      {refText !== null && <PathText path={m ? m[1]! : refText} line={m ? m[2] : null} />}
      {refText !== null && <CopyButton text={refText} label={t(url ? "facts.inspector.copyUrl" : "facts.inspector.copyPath")} />}
    </section>
  );
}
function FactSummary({ fact, source }: { fact: FactInspector_fact$key; source?: string }) {
  const f = useFragment(factInspectorFragment, fact);
  const state = f.freshness.toLowerCase() as FreshnessState;
  const organisation = f.work && f.project === null;
  const type = f.type.toLowerCase();
  const stale = state === "check" && f.staleReasons.length > 0;
  const fileOwned = f.owner === "FILE";
  return (
    <Inspector title={f.displayId} source={source}>
      <section className="ah-inspector__section ah-facts__status">
        <Freshness state={state} title={f.staleReasons.join("\n") || undefined} />
        {f.needsCheck && state === "fresh" && (
          <Chip icon="time" title={t("facts.inspector.needsCheck")}>
            {t("facts.inspector.needsCheckChip")}
          </Chip>
        )}
        {organisation ? (
          <Chip icon="group">{t("facts.inspector.organisation")}</Chip>
        ) : (
          fileOwned && (
            <Chip icon="lock" title={f.fileOwnedPath ? t("facts.inspector.fileOwnedText", { path: f.fileOwnedPath }) : undefined}>
              {t("facts.inspector.fileOwned")}
            </Chip>
          )
        )}
        {f.work && <WorkMarker />}
      </section>
      {organisation && (
        <Section title={t("facts.inspector.shownHere")} icon="group">
          {t("facts.inspector.shownHereText", { org: f.orgName })}
        </Section>
      )}
      {fileOwned && f.fileOwnedPath && (
        <Section title={t("facts.inspector.fileOwnedSection")} icon="lock">
          {t("facts.inspector.fileOwnedText", { path: f.fileOwnedPath })}
        </Section>
      )}
      {stale && (
        <Section title={t("facts.inspector.whyStale")} icon="time">
          {f.staleReasons.map((r) => (
            <span key={r} className="ah-facts__line">
              {r}
            </span>
          ))}
        </Section>
      )}
      {f.needsCheck && !stale && (
        <Section title={t("facts.inspector.whyCheck")} icon="time">
          {t("facts.inspector.needsCheck")}
        </Section>
      )}
      {f.retireReason && (
        <Section title={t("facts.inspector.retiredSection")} icon="remove">
          {t("facts.inspector.retired", { reason: f.retireReason })}
        </Section>
      )}
      <section className="ah-inspector__section">
        <h4 className="ah-rule-title">{t("facts.inspector.text")}</h4>
        <Prose text={f.text} />
      </section>
      {f.why && (
        <section className="ah-inspector__section">
          <h4 className="ah-rule-title">{t("facts.inspector.why")}</h4>
          <Prose text={f.why} />
        </section>
      )}
      {f.howToApply && (
        <section className="ah-inspector__section">
          <h4 className="ah-rule-title">{t("facts.inspector.how")}</h4>
          <Prose text={f.howToApply} />
        </section>
      )}
      <SourceBlock kind={f.source.kind} refText={f.source.ref ?? null} />
      <section className="ah-inspector__section" aria-label={t("facts.inspector.properties")}>
        <h4 className="ah-rule-title">{t("facts.inspector.properties")}</h4>
        <dl className="ah-facts__fields">
          <dt>{t("facts.inspector.type")}</dt>
          <dd className="ah-facts__card">
            <Chip variant="tag">{type}</Chip>
            {f.kind && <span className="ah-secondary">{f.kind}</span>}
          </dd>
          <dt>{t("facts.inspector.project")}</dt>
          <dd>
            {f.project ? (
              <ProjectBadge color={f.project.confirmed ? (f.project.colourSlot ?? null) : null} name={f.project.name} work={f.project.work} unconfirmed={!f.project.confirmed} />
            ) : organisation ? (
              <span className="ah-facts__card">
                <Icon name="group" size={12} />
                {f.orgName}
              </span>
            ) : (
              <span className="ah-secondary">{t("facts.list.everywhere")}</span>
            )}
          </dd>
          <dt>{t("facts.inspector.cards")}</dt>
          <dd className="ah-mono">{f.cards.length > 0 ? f.cards.map((c) => c.slug).join(", ") : t("facts.list.noCard")}</dd>
          <dt>{t("facts.inspector.verified")}</dt>
          <dd className="ah-mono">{f.verifiedAt ? formatDateTime(new Date(f.verifiedAt)) : t("facts.inspector.never")}</dd>
          <dt>{t("facts.inspector.check")}</dt>
          <dd className="ah-mono">{f.checkId ?? t("facts.inspector.none")}</dd>
        </dl>
      </section>
    </Inspector>
  );
}

function Section({ title, icon, children }: { title: string; icon: IconName; children: ReactNode }) {
  return (
    <section className="ah-inspector__section" aria-label={title}>
      <h4 className="ah-rule-title">{title}</h4>
      <div className="ah-facts__glyphline">
        <Icon name={icon} />
        <div className="ah-facts__lines">{children}</div>
      </div>
    </section>
  );
}

type Read = NonNullable<FactInspectorQuery$data["fact"]>;

/** The fact is read in the URL's scope (`node` answers null for a fact) and retained in the store, so a live
 * answer updates it in place. */
export function FactInspector({ factId, source, refetchKey = 0 }: { factId: string | null; source?: string; refetchKey?: number }) {
  const loc = useStore(location$);
  const scope = toFactFilterInput(parseFactsUrl(loc.split("?")[1] ?? "").filter).scope as Scope;
  if (factId === null) return <NothingSelected hint={t("facts.inspector.empty")} />;
  return <FactRead key={`${factId}|${JSON.stringify(scope)}`} displayId={factId} scope={scope} source={source} refetchKey={refetchKey} />;
}

function FactRead({ displayId, scope, source, refetchKey }: { displayId: string; scope: Scope; source?: string; refetchKey: number }) {
  const env = useRelayEnvironment();
  const [fact, setFact] = useState<Read | null | undefined | "failed">(undefined);
  const [again, setAgain] = useState(0);
  const [stale, setStale] = useState(false);
  const shown = useRef(false);
  shown.current = fact !== undefined && fact !== "failed";
  const [vars] = useState(() => ({ displayId, scope }));
  const [firstKey] = useState(refetchKey);
  const failed = fact === "failed" || stale;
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
    let sub: { dispose: () => void } | undefined;
    const op = createOperationDescriptor(getRequest(factQuery), vars);
    const kept = env.retain(op);
    fetchQuery<FactInspectorQuery>(env, factQuery, vars, { fetchPolicy: again > 0 || refetchKey !== firstKey ? "network-only" : "store-or-network" })
      .toPromise()
      .then(
        () => {
          if (!live) return;
          const snap = env.lookup(op.fragment);
          setStale(false);
          const read = (data: unknown) => setFact((data as FactInspectorQuery$data | null)?.fact ?? null);
          read(snap.data);
          sub = env.subscribe(snap, (next) => live && read(next.data));
        },
        () => {
          if (!live) return;
          if (shown.current) setStale(true);
          else setFact("failed");
        },
      );
    return () => {
      live = false;
      sub?.dispose();
      kept.dispose();
    };
  }, [env, vars, again, refetchKey, firstKey]);
  if (fact === undefined) return <InlineStatus busy>{t("facts.inspector.loading", { id: displayId })}</InlineStatus>;
  if (fact === "failed") return <p className="ah-inspector__section">{t("facts.inspector.failed", { id: displayId })}</p>;
  if (fact === null) return <p className="ah-inspector__section">{t("facts.inspector.missing", { id: displayId })}</p>;
  return (
    <>
      {stale && <InlineStatus tone="error">{t("facts.inspector.refreshFailed")}</InlineStatus>}
      <FactSummary fact={fact} source={source} />
    </>
  );
}

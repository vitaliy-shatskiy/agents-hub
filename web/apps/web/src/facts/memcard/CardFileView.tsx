import { useEffect, useMemo, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { verifyCardFile, type DecodedFile } from "@agentshub/core/facts/fileView";
import { toFactFilterInput } from "@agentshub/core/facts/filter";
import { t } from "@agentshub/core/i18n/t";
import { session } from "../../state";
import { Button } from "../../ui/Button";
import { Chip } from "../../ui/Chip";
import { CodeBlock } from "../../ui/CodeBlock";
import { Skeleton } from "../../ui/Skeleton";
import { Banner, InlineStatus } from "../../ui/ui";
import type { FactsPaneProps } from "../FactsScreen";
import { CardRoundTrip, type CardReadResult } from "./CardRoundTrip";
import type { CardFileViewQuery, CardFileViewQuery$data } from "./__generated__/CardFileViewQuery.graphql";

const fileQuery = graphql`
  query CardFileViewQuery($card: ID!, $scope: FactScopeInput!) {
    cardFile(card: $card, scope: $scope) {
      card {
        id
        slug
        realPath
        owner
      }
      bytesBase64
      sha256
      size
      tooLarge
      missing
      unreadable
      hasBom
      lineEnding
      endsWithNewline
      name
      type
      description
      generated
      equal
      firstDifference {
        line
        expected
        actual
        reason
      }
      spans {
        firstLine
        lastLine
        fact {
          id
          displayId
          freshness
        }
      }
    }
  }
`;

export type CardFileData = CardFileViewQuery$data["cardFile"];
type Span = CardFileData["spans"][number];
type Checked = { data: CardFileData; result: { ok: true; file: DecodedFile } | { ok: false } | null };

/** The narrowest span holding the line; `firstLine` and `lastLine` are inclusive. */
export function spanAt(spans: readonly Span[], line: number): Span | undefined {
  let best: Span | undefined;
  for (const s of spans) if (s.firstLine <= line && line <= s.lastLine && (!best || s.lastLine - s.firstLine < best.lastLine - best.firstLine)) best = s;
  return best;
}

const range = (s: Span) => Array.from({ length: s.lastLine - s.firstLine + 1 }, (_, i) => s.firstLine + i);
const size = (n: number) => (n < 1024 ? t("facts.memcard.bytes", { n }) : t("facts.memcard.kib", { n: (n / 1024).toFixed(1) }));
/** The bytes a forced read left differing, per card: the way out stays hidden until the file changes, also across
 * unmounts. */
const stuckReads = new Map<string, string>();

/** FNV-1a: a short key for a generated text. */
function textKey(text: string): string {
  let h = 0x811c9dc5;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 0x01000193);
  return (h >>> 0).toString(16);
}
const stuckKey = (sha256: string, generated: string) => `${sha256.toLowerCase()}|${textKey(generated)}`;

const endings: Record<DecodedFile["lineEnding"], Parameters<typeof t>[0] | null> = { crlf: "facts.memcard.crlf", lf: "facts.memcard.lf", mixed: "facts.memcard.mixed", none: null };

/** Nothing of the file is shown until the received bytes hash to the server's SHA-256. A line picks its fact only
 * while the file matches the rendering the spans count. */
export function CardFileView({ cardId, url, setUrl, live }: FactsPaneProps & { cardId: string }) {
  const env = useRelayEnvironment();
  const scopeKey = JSON.stringify(toFactFilterInput(url.filter).scope);
  const scope = useMemo(() => JSON.parse(scopeKey) as { project?: string; org?: string }, [scopeKey]);
  const [answer, setAnswer] = useState<CardFileData | undefined | "failed">(undefined);
  const [again, setAgain] = useState(0);
  const [checked, setChecked] = useState<Checked | null>(null);
  const [, setStuckSeen] = useState(0);
  // A pick holds only for the bytes it was made on.
  const [pick, setPick] = useState<{ line: number; fact: string | null; hash: string } | null>(null);
  const reload = () => setAgain((n) => n + 1);

  useEffect(() => {
    let on = true;
    fetchQuery<CardFileViewQuery>(env, fileQuery, { card: cardId, scope }, { fetchPolicy: "network-only" })
      .toPromise()
      .then(
        (d) => on && setAnswer(d ? d.cardFile : "failed"),
        () => on && setAnswer((a) => (a === undefined || a === "failed" ? "failed" : a)),
      );
    return () => {
      on = false;
    };
  }, [env, cardId, scope, again]);

  useEffect(() => {
    const off = live.on((changed) => changed.length > 0 && reload());
    const offAll = live.onRefetch(reload);
    return () => {
      off();
      offAll();
    };
  }, [live]);

  // A read refused behind the expired banner is repeated after the sign-in.
  const failed = answer === "failed";
  useEffect(() => {
    if (!failed) return;
    let was = session.get();
    return session.subscribe(() => {
      const now = session.get();
      if (now === "signedIn" && was !== "signedIn") reload();
      was = now;
    });
  }, [failed]);

  useEffect(() => {
    if (answer === undefined || answer === "failed") return;
    if (answer.missing || answer.unreadable != null || answer.bytesBase64 == null || answer.sha256 == null) {
      setChecked({ data: answer, result: null });
      return;
    }
    let on = true;
    void verifyCardFile(answer.bytesBase64, answer.sha256).then((r) => on && setChecked({ data: answer, result: r.ok ? r : { ok: false } }));
    return () => {
      on = false;
    };
  }, [answer]);

  const lastSelected = useRef(url.selected);
  useEffect(() => {
    if (lastSelected.current === url.selected) return;
    lastSelected.current = url.selected;
    setPick((p) => (p && p.fact !== url.selected ? null : p));
  }, [url.selected]);

  if (checked === null)
    return answer === "failed" ? (
      <Banner tone="error" actions={[{ label: t("facts.memcard.reload"), onClick: reload }]}>
        {t("facts.memcard.failed")}
      </Banner>
    ) : (
      <Skeleton variant="text" label={t("facts.memcard.loading")} delay={300} />
    );

  const { data, result } = checked;
  const banner = (tone: "warning" | "error", text: string, reloadable = false) => (
    <Banner tone={tone} actions={reloadable ? [{ label: t("facts.memcard.reload"), onClick: reload }] : []}>
      {text}
    </Banner>
  );
  if (data.missing) return banner("warning", t("facts.memcard.missing", { path: data.card.realPath }), true);
  if (data.unreadable != null) return banner("warning", t("facts.memcard.unreadable", { reason: data.unreadable }), true);
  if (data.tooLarge)
    return (
      <>
        <section className="flex flex-wrap items-center gap-2 px-3 py-2" aria-label={t("facts.memcard.strip")}>
          {data.sha256 && <HashChip hash={data.sha256.toLowerCase()} unchecked />}
          <span className="ah-mono">{size(data.size)}</span>
          {!data.equal && <Chip tone="warning">{t("facts.memcard.differs")}</Chip>}
        </section>
        <InlineStatus tone="info">{t("facts.memcard.tooLarge")}</InlineStatus>
        {!data.equal && <InlineStatus tone="info">{t("facts.memcard.cannotCompare")}</InlineStatus>}
      </>
    );
  if (result === null) return banner("warning", t("facts.memcard.failed"), true);
  if (!result.ok) return banner("error", t("facts.memcard.hashMismatch"), true);

  const file = result.file;
  const hash = data.sha256!.toLowerCase();
  const differs = !data.equal;
  // The spans count the lines of the server's rendering, which are the file's only while the two are equal.
  const spans = differs ? [] : data.spans;
  const held = pick && pick.hash === hash ? pick : null;
  const selected = held ? held.fact : url.selected;
  const shownSpan = held ? spanAt(spans, held.line) : spans.find((s) => s.fact.displayId === url.selected);
  const highlight = differs ? [] : shownSpan ? range(shownSpan) : held ? [held.line] : [];
  const choose = (line: number, fact: string | null) => {
    setPick({ line, fact, hash });
    setUrl({ ...url, selected: fact }, true);
  };
  const stale: Span[] = [];
  for (const s of data.spans) if (s.fact.freshness === "CHECK" && !stale.some((x) => x.fact.id === s.fact.id)) stale.push(s);
  const walk = () => {
    const at = stale.findIndex((s) => s.fact.displayId === selected);
    const next = stale[(at + 1) % stale.length]!;
    choose(next.firstLine, next.fact.displayId);
  };
  const ending = endings[file.lineEnding];
  const onRead = (r: CardReadResult) => {
    if (!r.changed && !r.equal && r.sha256) stuckReads.set(cardId, stuckKey(r.sha256, r.generated));
    else stuckReads.delete(cardId);
    setStuckSeen((n) => n + 1);
    reload();
  };
  const diffLine = differs && data.firstDifference ? data.firstDifference.line : null;

  return (
    <div className="flex min-h-0 flex-col gap-2">
      <section className="flex flex-wrap items-center gap-2 px-3 py-2" aria-label={t("facts.memcard.strip")}>
        {data.name && <strong>{data.name}</strong>}
        {data.type && <Chip variant="tag">{data.type}</Chip>}
        {data.description && <span className="text-text-secondary">{data.description}</span>}
        <HashChip hash={hash} />
        <span className="ah-mono">{size(data.size)}</span>
        <span>{t(file.bom ? "facts.memcard.utf8Bom" : "facts.memcard.utf8")}</span>
        {ending && <span>{t(ending)}</span>}
        {!file.finalNewline && file.bytes.length > 0 && <span>{t("facts.memcard.noFinalNewline")}</span>}
        {stale.length > 0 && (
          <Chip tone="warning" onClick={differs ? undefined : walk} title={differs ? undefined : t("facts.memcard.staleWalk")}>
            {stale.length === 1 ? t("facts.memcard.staleOne") : t("facts.memcard.staleMany", { n: stale.length })}
          </Chip>
        )}
        <Chip tone={differs ? "warning" : "success"}>{t(differs ? "facts.memcard.differs" : "facts.memcard.matches")}</Chip>
      </section>
      {file.text === null ? (
        <>
          <InlineStatus tone="info">{t("facts.memcard.notUtf8")}</InlineStatus>
          {differs && <InlineStatus tone="info">{t("facts.memcard.cannotCompare")}</InlineStatus>}
        </>
      ) : (
        <>
          {differs && <CardRoundTrip key={hash} file={data} theirs={file.lines.join("\n")} bytes={file.bytes} scope={scope} stuck={stuckReads.get(cardId) === stuckKey(hash, data.generated)} onRead={onRead} />}
          {differs && <InlineStatus tone="info">{t("facts.memcard.linesUnmapped")}</InlineStatus>}
          {file.text === "" ? (
            <InlineStatus tone="info">{t("facts.memcard.empty")}</InlineStatus>
          ) : (
            <CodeBlock
              code={file.lines.join("\n") + "\n"}
              lang="text"
              title={data.card.realPath.split(/[\\/]/).pop()}
              copy={false}
              wrap
              lineNumbers
              highlight={highlight}
              diff={diffLine !== null ? { [diffLine]: "changed" } : undefined}
              onLineClick={differs ? undefined : (line) => choose(line, spanAt(spans, line)?.fact.displayId ?? null)}
            />
          )}
        </>
      )}
    </div>
  );
}

function HashChip({ hash, unchecked }: { hash: string; unchecked?: boolean }) {
  return (
    <span className="inline-flex items-center gap-1">
      <span className="ah-mono">{t(unchecked ? "facts.memcard.hashUnchecked" : "facts.memcard.hash", { hash })}</span>
      <Button small iconOnly icon="copy" label={t("facts.memcard.copyHash")} onClick={() => void navigator.clipboard?.writeText(hash).catch(() => undefined)} />
    </span>
  );
}

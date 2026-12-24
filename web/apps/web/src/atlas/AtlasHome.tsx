import { useRef, useState, type KeyboardEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import { kindFaceOf } from "@agentshub/core/graph/vocab";
import type { AtlasViewId } from "@agentshub/core/atlas/views";
import { ViewCard } from "../ui/atlas/ViewCard";
import { EmptyState } from "../ui/EmptyState";
import { Kbd } from "../ui/Kbd";
import { Skeleton } from "../ui/Skeleton";
import { Banner, Icon } from "../ui/ui";
import { grouped, plural, staleReason, unitsText, viewInfo, viewTitle, when } from "./atlasText";
import type { AtlasHit, AtlasHitGroup, AtlasHomeData } from "./types";

export interface AtlasHomeProps {
  home: AtlasHomeData | null;
  loading: boolean;
  selected: AtlasViewId | null;
  onSelect: (view: AtlasViewId) => void;
  onOpen: (view: AtlasViewId) => void;
  q: string;
  results: readonly AtlasHitGroup[] | null;
  searchError: string | null;
  onQuery: (q: string) => void;
  onHit: (view: AtlasViewId, hit: AtlasHit) => void;
}

/** The server's cap on the search text (AtlasService). */
export const atlasSearchMax = 256;

export const listed = (groups: readonly AtlasHitGroup[] | null) => (groups ?? []).reduce((n, g) => n + g.hits.length, 0);

export function AtlasHome(p: AtlasHomeProps) {
  const input = useRef<HTMLInputElement>(null);
  const [inGrid, setInGrid] = useState(false);
  const searching = p.q.trim() !== "";
  const first = (p.results ?? []).find((g) => g.hits.length > 0);
  const onKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    if (e.key === "Enter" && first) {
      e.preventDefault();
      p.onHit(first.view, first.hits[0] as AtlasHit);
    } else if (e.key === "Escape" && p.q !== "") {
      e.preventDefault();
      p.onQuery("");
    }
  };
  return (
    <div className="ah-atlas__home">
      <div className="ah-atlas__home-head">
        <h1 className="ah-title">{t("atlasFrame.home")}</h1>
        <span className="ah-secondary">{t("atlasFrame.homeSubtitle")}</span>
      </div>
      <div className="ah-atlas__search" data-atlas-search="">
        <label className="ah-input">
          <Icon name="search" />
          <input
            name="atlas-search"
            ref={input}
            type="search"
            aria-label={t("atlasFrame.search")}
            placeholder={t("atlasFrame.searchPlaceholder")}
            value={p.q}
            onChange={(e) => p.onQuery(e.currentTarget.value)}
            onKeyDown={onKey}
            maxLength={atlasSearchMax}
            className="ah-input__el"
          />
          <Kbd>/</Kbd>
        </label>
      </div>
      {searching ? (
        p.searchError !== null ? (
          <div data-atlas-results="">
            <Banner tone="error">{t("atlasFrame.searchFailed", { reason: p.searchError })}</Banner>
          </div>
        ) : p.results === null ? (
          <Skeleton variant="block" height="120px" label={t("atlasFrame.searching")} />
        ) : p.results.length === 0 ? (
          <EmptyState icon="search" title={t("atlasFrame.noResult", { text: p.q.trim() })}>
            {t("atlasFrame.noResultText")}
          </EmptyState>
        ) : (
          <div className="ah-links" data-atlas-results="">
            {p.results.map((g) => (
              <section key={g.view} className="ah-links__group" aria-label={t(plural("atlasFrame.searchGroup", g.total), { view: viewTitle(g.view), count: grouped(g.total) })} data-group={g.view}>
                <h4 className="ah-rule-title">
                  <Icon name={viewInfo(g.view).icon} />
                  <span>{viewTitle(g.view)}</span>
                  <span className="ah-badge" data-total="">
                    {g.total > g.hits.length ? t("list.count", { shown: grouped(g.hits.length), total: grouped(g.total) }) : grouped(g.total)}
                  </span>
                </h4>
                {g.hits.map((h) => (
                  <button key={h.ref} type="button" className="ah-links__row" title={h.ref} data-hit={h.ref} onClick={() => p.onHit(g.view, h)}>
                    <Icon name={kindFaceOf(h.kind, false).icon} />
                    <span className="ah-links__title">{h.label || h.key}</span>
                    <span className="ah-links__end ah-mono">{h.kind}</span>
                  </button>
                ))}
              </section>
            ))}
          </div>
        )
      ) : p.home === null ? (
        p.loading ? (
          <Skeleton variant="block" height="240px" label={t("atlasFrame.loading")} />
        ) : null
      ) : (
        <div
          className="ah-atlas__grid"
          role="list"
          aria-label={t("atlasFrame.views")}
          onFocus={() => setInGrid(true)}
          onBlur={(e) => {
            if (!e.currentTarget.contains(e.relatedTarget)) setInGrid(false);
          }}
        >
          {p.home.cards.map((c) => {
            const info = viewInfo(c.view);
            return (
              <div key={c.view} role="listitem" className="contents">
                <ViewCard
                  id={c.view}
                  title={t(info.titleKey)}
                  icon={info.icon}
                  question={t(info.questionKey)}
                  counts={unitsText(c.units, c.capped)}
                  generated={when(c.generatedAt)}
                  stale={staleReason(c.stale)}
                  kbd={["G", info.jump]}
                  selected={p.selected === c.view}
                  active={inGrid}
                  onSelect={() => p.onSelect(c.view)}
                  onOpen={() => p.onOpen(c.view)}
                />
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

export function homeViewsText(home: AtlasHomeData | null): string | null {
  if (home === null) return null;
  const stale = home.cards.filter((c) => c.stale !== null).length;
  return [t(plural("atlasFrame.homeViews", home.cards.length), { count: grouped(home.cards.length) }), t("atlasFrame.homeStale", { count: grouped(stale) })].join(t("atlas.footer.join"));
}

export function homeFooterText(q: string, results: readonly AtlasHitGroup[] | null): string | null {
  if (q.trim() === "" || results === null) return null;
  const n = listed(results);
  return t(plural("atlasFrame.results", n), { count: grouped(n) });
}

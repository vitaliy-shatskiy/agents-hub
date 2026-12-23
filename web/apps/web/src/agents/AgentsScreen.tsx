import { useId, useMemo, useState, type ReactNode } from "react";
import { formatDate, formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import type { ScreenProps } from "../shell/screen";
import { WriteButton } from "../shell/WriteButton";
import { Badge, Chip } from "../ui/Chip";
import { Legend } from "../ui/diagram/Legend";
import { EmptyState } from "../ui/EmptyState";
import { SegmentedControl } from "../ui/SegmentedControl";
import { Banner, cx, Icon, InlineStatus } from "../ui/ui";
import { agentClasses, ageText, classesOf, classLabel, count, daysOf, exact, groupsOf, tokenSum, totalsOf, usd, vizOf, type ClassFilter, type Day } from "./usage";
import { periods, useAgentUsageQuery, type Period, type Usage } from "./useAgentUsageQuery";
import "./agents.css";

/** The Agents page. A missing or unreadable snapshot is an empty state with Refresh, a stale one a badge, never an
 * error page. */
export function AgentsScreen({ children }: ScreenProps) {
  const [period, setPeriod] = useState<Period>("7d");
  const [cls, setCls] = useState<ClassFilter>("all");
  const usage = useAgentUsageQuery(period);
  const { data, refresh, refreshing, refreshError } = usage;
  const stale = data?.state === "STALE";
  const age = data?.ageSeconds != null ? ageText(data.ageSeconds) : null;

  const refreshButton = (variant: "default" | "primary") => (
    <WriteButton variant={variant} small icon="update" disabled={refreshing} onClick={refresh}>
      {t("agents.refresh")}
    </WriteButton>
  );

  let body: ReactNode;
  if (!data) {
    body = usage.error ? (
      <Banner tone="error" actions={[{ label: t("common.retry"), onClick: usage.reload }]}>
        {t("agents.loadFailed", { error: usage.error })}
      </Banner>
    ) : (
      <InlineStatus busy>{t("agents.loading")}</InlineStatus>
    );
  } else if (data.state === "MISSING" || data.state === "UNREADABLE") {
    const missing = data.state === "MISSING";
    body = (
      <EmptyState icon="agents" title={t(missing ? "agents.missing.title" : "agents.unreadable.title")} actions={refreshButton("primary")}>
        {t(missing ? "agents.missing.text" : "agents.unreadable.text")}
        {data.error && (
          <>
            <br />
            {t("agents.unreadable.reason", { error: data.error })}
          </>
        )}
      </EmptyState>
    );
  } else {
    body = <UsageBody usage={data} from={usage.from} cls={cls} />;
  }

  return children({
    main: (
      <section className="ah-island min-w-0 flex-1" aria-labelledby="agents-title">
        <header className="ah-island__header ah-island__header--ruled">
          <h2 className="ah-island__title" id="agents-title">
            {t("agents.title")}
          </h2>
          <span className="ah-island__summary" data-agents="age">
            {data?.generated ? t("agents.snapshot", { date: formatDateTime(new Date(data.generated)), age: age ?? "" }) : data ? t("agents.snapshot.none") : ""}
          </span>
          {stale && age && (
            <span className="ah-chip ah-chip--fresh-stale" title={t("agents.staleTip")} data-agents="stale">
              <Icon name="time" size={12} />
              <span>{t("agents.stale", { age })}</span>
            </span>
          )}
          <div className="ah-island__actions">{refreshButton("default")}</div>
        </header>
        <div className="ah-agents__bar" role="group" aria-label={t("agents.filters")}>
          <SegmentedControl<Period> label={t("agents.period")} items={periods.map((id) => ({ id, label: t(`agents.period.${id}`) }))} value={period} onChange={setPeriod} />
          <SegmentedControl<ClassFilter> label={t("agents.class")} items={(["all", ...agentClasses] as const).map((id) => ({ id, label: t(`agents.class.${id}`) }))} value={cls} onChange={setCls} />
          {refreshing && <InlineStatus busy>{t("agents.refreshing")}</InlineStatus>}
          {refreshError && <InlineStatus tone="error">{t("agents.refreshFailed", { error: refreshError })}</InlineStatus>}
          {data && usage.error && <InlineStatus tone="error">{t("agents.loadFailed", { error: usage.error })}</InlineStatus>}
        </div>
        <div className="ah-island__body">{body}</div>
      </section>
    ),
  });
}

function UsageBody({ usage, from, cls }: { usage: Usage; from: Date; cls: ClassFilter }) {
  const runs = useMemo(() => (cls === "all" ? usage.runs : usage.runs.filter((r) => r.cls === cls)), [usage, cls]);
  const totals = useMemo(() => totalsOf(runs), [runs]);
  const groups = useMemo(() => groupsOf(runs), [runs]);
  const days = useMemo(() => daysOf(runs, from, new Date()), [runs, from]);
  const classes = classesOf(runs.map((r) => r.cls));
  const down = cls === "all" ? usage.down : usage.down.filter((d) => d.cls === cls);
  const gaps = usage.sources.filter((s) => !s.ok);
  const skipped = usage.sources.filter((s) => s.ok && (s.skipped ?? 0) > 0);

  return (
    <div className="ah-agents__body">
      {(gaps.length > 0 || skipped.length > 0) && (
        <Banner tone="warning">{[...gaps.map((s) => t("agents.gap", { name: s.name, error: s.error ?? t("agents.gapUnknown") })), ...skipped.map((s) => t("agents.skipped", { name: s.name, n: s.skipped! }))].join(" ")}</Banner>
      )}

      <dl className="ah-agents__totals" aria-label={t("agents.totals")}>
        <Stat label={t("agents.totals.runs")} name="runs">
          <span className="ah-agents__value">{exact(totals.runs)}</span>
        </Stat>
        <Stat label={t("agents.totals.cost")} name="cost">
          <span className="ah-agents__value">
            {usd(totals.costUsd)}
            {totals.estimated && <Estimated />}
          </span>
        </Stat>
        <Stat label={t("agents.totals.tokens")} name="tokens">
          <span className="ah-agents__value" title={exact(tokenSum(totals.tokens))}>
            {count(tokenSum(totals.tokens))}
          </span>
          <span className="ah-agents__muted">{t("agents.totals.tokenSplit", { in: count(totals.tokens.in), out: count(totals.tokens.out), read: count(totals.tokens.cacheRead), write: count(totals.tokens.cacheWrite) })}</span>
        </Stat>
        <Stat label={t("agents.totals.failed")} name="failed">
          <span className="ah-agents__value">
            {exact(totals.failed)}
            {totals.failed > 0 && <span className="ah-agents__muted">{t("agents.totals.failedCost", { usd: usd(totals.failedUsd) })}</span>}
            {totals.failed > 0 && totals.failedEstimated && <Estimated />}
          </span>
          {totals.failed > 0 ? (
            <ul className="ah-agents__list ah-agents__muted">
              {totals.failedByClass.map((f) => (
                <li key={f.cls} data-failed={f.cls}>
                  {t("agents.totals.failedClass", { cls: classLabel(f.cls), n: f.runs, usd: usd(f.costUsd) })}
                </li>
              ))}
            </ul>
          ) : (
            <span className="ah-agents__muted">{t("agents.totals.noFailures")}</span>
          )}
        </Stat>
      </dl>

      <div className="ah-agents__charts">
        <DayBars title={t("agents.chart.runs")} days={days} classes={classes} value={(x) => x.runs} format={exact} />
        <DayBars title={t("agents.chart.cost")} days={days} classes={classes} value={(x) => x.costUsd} format={usd} />
      </div>
      {classes.length > 0 && <Legend row title={t("agents.chart.legend")} items={classes.map((c) => ({ viz: vizOf(c), label: classLabel(c) }))} />}

      <Groups groups={groups} />

      <div className="ah-agents__panels">
        {/* The snapshot gives quotas and credits no class, so the class filter does not apply to them. */}
        <Panel title={t("agents.quotas")} empty={usage.quotas.length === 0 ? t("agents.quotas.none") : null}>
          <thead>
            <tr>
              <th>{t("agents.quotas.pool")}</th>
              <th className="ah-cell--num">{t("agents.quotas.used")}</th>
              <th>{t("agents.quotas.state")}</th>
            </tr>
          </thead>
          <tbody>
            {usage.quotas.map((q) => (
              <tr key={q.pool} data-pool={q.pool}>
                <td className="ah-cell--mono">{q.pool}</td>
                <td className="ah-cell--num">{q.usedToday === null ? t("agents.quotas.unknown") : q.limitToday === null ? exact(q.usedToday) : t("agents.quotas.usedOf", { used: exact(q.usedToday), limit: exact(q.limitToday) })}</td>
                <td>{q.spent === null ? <Chip>{t("agents.quotas.unknown")}</Chip> : q.spent ? <Chip tone="error">{t("agents.quotas.spent")}</Chip> : <Chip tone="success">{t("agents.quotas.left")}</Chip>}</td>
              </tr>
            ))}
          </tbody>
        </Panel>

        <Panel title={t("agents.credits")} empty={usage.credits.length === 0 ? t("agents.credits.none") : null} note={usage.credits.length > 0 ? t("agents.credits.note") : null}>
          <thead>
            <tr>
              <th>{t("agents.credits.account")}</th>
              <th className="ah-cell--num">{t("agents.credits.grant")}</th>
              <th className="ah-cell--num">{t("agents.credits.spent")}</th>
              <th className="ah-cell--num">{t("agents.credits.left")}</th>
              <th className="ah-cell--num">{t("agents.credits.pace")}</th>
              <th>{t("agents.credits.expires")}</th>
            </tr>
          </thead>
          <tbody>
            {usage.credits.map((c) => (
              <tr key={c.account} data-account={c.account}>
                <td className="ah-cell--mono">{c.account}</td>
                <td className="ah-cell--num">{usd(c.grantUsd)}</td>
                <td className="ah-cell--num">{usd(c.spentUsd)}</td>
                <td className="ah-cell--num">{t("agents.credits.leftValue", { usd: usd(c.leftUsdEstimate) })}</td>
                <td className="ah-cell--num">{c.paceUsdPerDayNeeded === null ? "" : t("agents.perDay", { usd: usd(c.paceUsdPerDayNeeded) })}</td>
                <td className="ah-cell--mono">{c.expires ? formatDate(new Date(c.expires)) : t("agents.credits.never")}</td>
              </tr>
            ))}
          </tbody>
        </Panel>

        <Panel title={t("agents.down")} empty={down.length === 0 ? t("agents.down.none") : null}>
          <thead>
            <tr>
              <th>{t("agents.down.class")}</th>
              <th>{t("agents.down.reason")}</th>
              <th>{t("agents.down.lastSeen")}</th>
            </tr>
          </thead>
          <tbody>
            {down.map((d, i) => (
              <tr key={`${d.cls}|${i}`} data-down={d.cls}>
                <td>{classLabel(d.cls)}</td>
                <td>{d.reason}</td>
                <td className="ah-cell--mono">{d.lastSeen ? formatDateTime(new Date(d.lastSeen)) : ""}</td>
              </tr>
            ))}
          </tbody>
        </Panel>
      </div>
    </div>
  );
}

function Stat({ label, name, children }: { label: string; name: string; children: ReactNode }) {
  return (
    <div className="ah-agents__stat" data-total={name}>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}

function Estimated() {
  return (
    <span className="ah-tag" title={t("agents.estimatedTip")}>
      {t("agents.estimated")}
    </span>
  );
}

/** Colour never carries the class alone: each column's name and tooltip say its date, total and classes. */
function DayBars({ title, days, classes, value, format }: { title: string; days: Day[]; classes: string[]; value: (x: { runs: number; costUsd: number }) => number; format: (n: number) => string }) {
  const id = useId();
  const max = Math.max(0, ...days.map((d) => value(d)));
  return (
    <figure className="ah-agents__chart" aria-labelledby={id}>
      <figcaption className="ah-agents__heading" id={id}>
        {title}
      </figcaption>
      <div className="ah-agents__bars">
        {days.map((d) => {
          const parts = classes.flatMap((c) => {
            const x = d.byClass.get(c);
            return x && value(x) > 0 ? [{ c, v: value(x) }] : [];
          });
          const date = formatDate(d.day);
          const total = format(value(d));
          const label = parts.length > 0 ? t("agents.chart.dayParts", { date, total, parts: parts.map((p) => t("agents.chart.part", { cls: classLabel(p.c), value: format(p.v) })).join(", ") }) : t("agents.chart.day", { date, total });
          return (
            <div key={date} className="ah-agents__day" role="img" aria-label={label} title={label} data-day={date}>
              {parts.map((p) => (
                <span key={p.c} className={cx("ah-agents__seg", `ah-viz-${vizOf(p.c)}`)} style={{ height: `${(p.v / max) * 100}%` }} />
              ))}
            </div>
          );
        })}
      </div>
      {days.length > 0 && (
        <div className="ah-agents__axis">
          <span>{formatDate(days[0]!.day)}</span>
          {days.length > 1 && <span>{formatDate(days[days.length - 1]!.day)}</span>}
        </div>
      )}
    </figure>
  );
}

function Groups({ groups }: { groups: ReturnType<typeof groupsOf> }) {
  if (groups.length === 0) return <p className="ah-agents__muted">{t("agents.runs.none")}</p>;
  return (
    <div className="ah-agents__box">
      <div className="ah-table-wrap">
        <table className="ah-table" aria-label={t("agents.table.label")}>
          <thead>
            <tr>
              <th>{t("agents.col.model")}</th>
              <th>{t("agents.col.effort")}</th>
              <th className="ah-cell--num">{t("agents.col.runs")}</th>
              <th className="ah-cell--num">{t("agents.col.mean")}</th>
              <th className="ah-cell--num">{t("agents.col.median")}</th>
              <th className="ah-cell--num">{t("agents.col.max")}</th>
              <th className="ah-cell--num">{t("agents.col.tokens")}</th>
              <th className="ah-cell--num">{t("agents.col.failures")}</th>
            </tr>
          </thead>
          {groups.map((g) => (
            <tbody key={g.cls} data-class={g.cls}>
              <tr className="ah-table__group">
                <th colSpan={8} scope="colgroup">
                  {classLabel(g.cls)}
                  <Badge>{g.runs}</Badge>
                </th>
              </tr>
              {g.rows.map((r) => (
                <tr key={`${r.model ?? ""}|${r.effort ?? ""}`} data-row={`${r.model ?? ""}|${r.effort ?? ""}`}>
                  <td className={r.model ? "ah-cell--mono" : "ah-cell--meta"}>{r.model ?? t("agents.model.none")}</td>
                  <td className={r.effort ? "ah-cell--mono" : "ah-cell--meta"}>{r.effort ?? t("agents.effort.none")}</td>
                  <td className="ah-cell--num">{exact(r.runs)}</td>
                  <td className="ah-cell--num">
                    {usd(r.meanUsd)} {r.estimated && <Estimated />}
                  </td>
                  <td className="ah-cell--num">
                    {usd(r.medianUsd)} {r.estimated && <Estimated />}
                  </td>
                  <td className="ah-cell--num">
                    {usd(r.maxUsd)} {r.estimated && <Estimated />}
                  </td>
                  <td className="ah-cell--num" title={exact(r.tokens)}>
                    {count(r.tokens)}
                  </td>
                  <td className="ah-cell--num">{r.failed > 0 ? t("agents.failures.cell", { n: r.failed, usd: usd(r.failedUsd) }) : "0"}</td>
                </tr>
              ))}
            </tbody>
          ))}
        </table>
      </div>
    </div>
  );
}

function Panel({ title, empty, note = null, children }: { title: string; empty: string | null; note?: string | null; children: ReactNode }) {
  const id = useId();
  return (
    <section aria-labelledby={id}>
      <h3 className="ah-agents__heading" id={id}>
        {title}
      </h3>
      {empty !== null ? (
        <p className="ah-agents__muted">{empty}</p>
      ) : (
        <div className="ah-agents__box">
          <div className="ah-table-wrap">
            <table className="ah-table" aria-labelledby={id}>
              {children}
            </table>
          </div>
        </div>
      )}
      {note && <p className="ah-agents__note">{note}</p>}
    </section>
  );
}

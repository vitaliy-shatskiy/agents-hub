import { WriteButton } from "../shell/WriteButton";
import { useEffect, useMemo, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { primaryDirectory, switchBlocked } from "@agentshub/core/facts/directories";
import { t } from "@agentshub/core/i18n/t";
import { useStore } from "../state";
import { changeBus } from "../shell/changeBus";
import { Button } from "../ui/Button";
import { Chip } from "../ui/Chip";
import { DataTable, type Column } from "../ui/DataTable";
import { EmptyState } from "../ui/EmptyState";
import { ProgressBar } from "../ui/ProgressBar";
import { Skeleton } from "../ui/Skeleton";
import { ImportDialog } from "./dialogs/ImportDialog";
import { SwitchDialog } from "./dialogs/SwitchDialog";
import { useComparisons } from "./dirs/useComparisons";
import { dirRuns, dirsChanged, followSteps, type DirRun, type DirView, type RunMode } from "./dirs/switchRun";
import { openCard } from "./tabs";
import type { DirectorySwitchQuery, DirectorySwitchQuery$data } from "./__generated__/DirectorySwitchQuery.graphql";

const listQuery = graphql`
  query DirectorySwitchQuery {
    memoryDirectories {
      items {
        id
        key
        path
        orgName
        work
        noProject
        cards
        facts
        state
        configOrder
        project {
          name
        }
        shownBy {
          name
        }
        importStepUp {
          action
          subject
        }
        switchStepUp {
          action
          subject
        }
        switchBackStepUp {
          action
          subject
        }
      }
    }
  }
`;

const listEntities: ReadonlySet<string> = new Set(["memory-dir", "memory-rescan", "card-dir"]);

type Item = DirectorySwitchQuery$data["memoryDirectories"]["items"][number];

const lastSegment = (path: string) =>
  path
    .replace(/[\\/]+$/, "")
    .split(/[\\/]/)
    .pop() || path;
const targetOrNull = (x: { action: string; subject: string } | null | undefined) => (x ? { action: x.action, subject: x.subject } : null);

function toView(d: Item): DirView {
  return {
    id: d.id,
    key: d.key,
    path: d.path,
    orgName: d.orgName,
    work: d.work,
    noProject: d.noProject,
    cards: d.cards,
    facts: d.facts,
    // A state this client does not know offers no action and counts as nothing ready or running.
    ...(d.state === "NOT_IMPORTED" || d.state === "SHADOW" || d.state === "SWITCHING" || d.state === "SWITCHED" ? { state: d.state } : { state: "NOT_IMPORTED" as const, unknownState: d.state }),
    configOrder: d.configOrder,
    name: d.project?.name ?? lastSegment(d.path),
    shownBy: d.shownBy.map((p) => p.name),
    identical: null,
    differing: 0,
    firstDifferingCard: null,
    importStepUp: targetOrNull(d.importStepUp),
    switchStepUp: targetOrNull(d.switchStepUp),
    switchBackStepUp: targetOrNull(d.switchBackStepUp),
  };
}

/** Personal first, then each work organisation in the hub's order. */
function groupsOf(rows: DirView[]) {
  const personal = rows.filter((r) => !r.work);
  const orgs = [...new Set(rows.filter((r) => r.work).map((r) => r.orgName))];
  return [
    ...(personal.length ? [{ id: "personal", title: t("facts.dirs.personal"), count: personal.length, rows: personal }] : []),
    ...orgs.map((org) => {
      const of = rows.filter((r) => r.work && r.orgName === org);
      return { id: `org:${org}`, title: t("facts.dirs.workGroup", { org }), count: of.length, rows: of };
    }),
  ];
}

function useDirectories(): [DirView[] | null | "failed", () => void] {
  const env = useRelayEnvironment();
  const changed = useStore(dirsChanged);
  const [again, setAgain] = useState(0);
  const [list, setList] = useState<DirView[] | null | "failed">(null);
  useEffect(() => {
    let live = true;
    fetchQuery<DirectorySwitchQuery>(env, listQuery, {}, { fetchPolicy: "network-only" })
      .toPromise()
      .then(
        (d) => live && setList(d ? d.memoryDirectories.items.map(toView) : "failed"),
        () => live && setList("failed"),
      );
    return () => {
      live = false;
    };
  }, [env, again, changed]);
  useEffect(
    () =>
      changeBus.on((e) => {
        if (e.truncated || (e.entity !== null && listEntities.has(e.entity))) setAgain((n) => n + 1);
      }),
    [],
  );
  return [list, () => setAgain((n) => n + 1)];
}

/** A followed switch this long without a step makes the directories be read again: a final step that never
 * arrived, or a subscription waiting on a switch no longer running. */
export const followIdle = { ms: 10_000 };

/** A switch this page did not start (another tab, the CLI, a reload; D147): the row follows its steps. A row no
 * longer SWITCHING leaves `ids`, which ends the follow. */
function useFollowed(ids: string[], onEnd: () => void): Readonly<Record<string, DirRun>> {
  const env = useRelayEnvironment();
  const [followed, setFollowed] = useState<Readonly<Record<string, DirRun>>>({});
  const key = ids.join("\n");
  useEffect(() => {
    const list = key ? key.split("\n") : [];
    const drop = (id: string) =>
      setFollowed((f) => {
        const next = { ...f };
        delete next[id];
        return next;
      });
    const stops = list.map((id) => {
      let timer: ReturnType<typeof setTimeout> | undefined;
      const idle = () => {
        timer = setTimeout(() => {
          onEnd();
          idle();
        }, followIdle.ms);
      };
      idle();
      const stop = followSteps(
        env,
        id,
        (s) => {
          clearTimeout(timer);
          idle();
          setFollowed((f) => ({ ...f, [id]: { mode: "switch", ...s } }));
        },
        () => {
          clearTimeout(timer);
          drop(id);
          onEnd();
        },
      );
      return () => {
        clearTimeout(timer);
        stop();
      };
    });
    return () => {
      for (const stop of stops) stop();
      for (const id of list) drop(id);
    };
    // `key` stands for `ids`; `onEnd` only reads the list again
  }, [env, key]);
  return followed;
}

const stepKeys: Readonly<Record<number, "facts.dirs.dialog.step1" | "facts.dirs.dialog.step2" | "facts.dirs.dialog.step3" | "facts.dirs.dialog.step4">> = {
  1: "facts.dirs.dialog.step1",
  2: "facts.dirs.dialog.step2",
  3: "facts.dirs.dialog.step3",
  4: "facts.dirs.dialog.step4",
};

const stateChip = (r: DirView) => {
  if (r.unknownState !== undefined) return <Chip>{r.unknownState.toLowerCase()}</Chip>;
  if (r.state === "NOT_IMPORTED") return <Chip>{t("facts.dirs.state.notImported")}</Chip>;
  if (r.state === "SWITCHED") return <Chip tone="success">{t("facts.dirs.state.switched")}</Chip>;
  if (r.state === "SHADOW" && r.identical === true) return <Chip tone="info">{t("facts.dirs.state.ready")}</Chip>;
  return <Chip>{t("facts.dirs.state.shadow")}</Chip>;
};

/** One row per memory directory, grouped by organisation. Comparisons run one at a time, top row first (D151);
 * exactly one row has the primary action. */
export function DirectorySwitch() {
  const [list, reload] = useDirectories();
  const runs = useStore(dirRuns);
  const [selected, setSelected] = useState<string | null>(null);
  const [dialog, setDialog] = useState<{ id: string; mode: RunMode } | null>(null);

  const base = useMemo(() => (Array.isArray(list) ? groupsOf(list).flatMap((g) => g.rows) : []), [list]);
  const comparisons = useComparisons(base.filter((r) => r.state === "SHADOW" && !runs[r.id]).map((r) => r.id));
  const followed = useFollowed(
    base.filter((r) => r.state === "SWITCHING" && !runs[r.id]).map((r) => r.id),
    reload,
  );

  if (list === null) return <Skeleton variant="text" label={t("facts.dirs.loading")} delay={300} />;
  if (list === "failed") return <EmptyState icon="exception" title={t("facts.dirs.failed")} actions={<Button onClick={reload}>{t("common.retry")}</Button>} />;

  const runOf = (r: DirView): DirRun | null => runs[r.id] ?? followed[r.id] ?? (r.state === "SWITCHING" ? { mode: "switch", step: 0, of: 4, name: null } : null);
  const rows: DirView[] = base.map((r) => {
    const c = comparisons.get(r.id);
    const run = runOf(r);
    return {
      ...r,
      state: run && run.mode !== "import" ? "SWITCHING" : r.state,
      identical: c && c !== "loading" ? c.identical : null,
      differing: c && c !== "loading" ? c.differing : 0,
      firstDifferingCard: c && c !== "loading" ? c.firstDifferingCard : null,
    };
  });
  const primary = primaryDirectory(rows);

  const original = new Map(base.map((r) => [r.id, r]));
  const live = (id: string) => {
    const r = rows.find((x) => x.id === id);
    const o = original.get(id);
    return r && o ? { ...o, identical: r.identical, differing: r.differing, firstDifferingCard: r.firstDifferingCard } : null;
  };
  const dialogDir = dialog ? live(dialog.id) : null;
  const importDialog = dialog?.mode === "import" && dialogDir && <ImportDialog dir={dialogDir} onClose={() => setDialog(null)} />;

  if (rows.every((r) => r.state === "NOT_IMPORTED" && r.unknownState === undefined && !runs[r.id])) {
    const first = base.find((r) => r.importStepUp !== null);
    return (
      <>
        <EmptyState icon="import" title={t("facts.dirs.empty")} actions={first ? <WriteButton onClick={() => setDialog({ id: first.id, mode: "import" })}>{t("facts.dirs.import")}</WriteButton> : undefined}>
          {t("facts.dirs.emptyText")}
        </EmptyState>
        {importDialog}
      </>
    );
  }

  const running = (r: DirView) => runOf(original.get(r.id) ?? r);
  const open = (r: DirView, mode: RunMode) => setDialog({ id: r.id, mode });
  const blockedOf = (id: string) => {
    const r = rows.find((x) => x.id === id);
    if (!r) return null;
    return running(r) ? t("facts.dir.oneAtATime", { name: r.name }) : switchBlocked(r, rows);
  };

  const actionsOf = (r: DirView) => {
    const run = running(r);
    if (run) {
      if (run.mode === "import") return t("facts.dirs.importing");
      return run.step > 0 ? t("facts.dirs.step", { step: run.step, of: run.of }) : t("facts.dirs.starting");
    }
    if (r.unknownState !== undefined) return null;
    if (r.state === "NOT_IMPORTED")
      return r.importStepUp ? (
        <WriteButton small onClick={() => open(r, "import")}>
          {t("facts.dirs.import")}
        </WriteButton>
      ) : null;
    const back = r.state === "SWITCHED";
    if (back ? !r.switchBackStepUp : !r.switchStepUp) return null;
    const blocked = switchBlocked(r, rows);
    return (
      <span title={blocked ?? undefined}>
        <WriteButton small variant={!back && primary === r.id ? "primary" : "default"} disabled={blocked !== null} onClick={() => open(r, back ? "back" : "switch")}>
          {t(back ? "facts.dirs.switchBack" : "facts.dirs.switch")}
        </WriteButton>
      </span>
    );
  };

  const compareOf = (r: DirView) => {
    const run = running(r);
    if (run) {
      const k = stepKeys[run.step];
      return k ? t(k) : (run.name ?? "");
    }
    if (r.state !== "SHADOW") return "";
    const c = comparisons.get(r.id);
    if (c === undefined) return <span className="text-text-secondary">{t("facts.dirs.notCompared")}</span>;
    if (c === "loading") return <span className="text-text-secondary">{t("facts.dirs.comparing")}</span>;
    if (c.identical) return t("facts.dirs.identical");
    const label = c.differing === 1 ? t("facts.dirs.differsOne") : t("facts.dirs.differsMany", { n: Math.max(1, c.differing) });
    const card = c.firstDifferingCard;
    return card ? (
      <button type="button" className="ah-link" onClick={() => openCard(card, "file")}>
        {label}
      </button>
    ) : (
      label
    );
  };

  const stateOf = (r: DirView) => {
    const run = running(r);
    if (!run) return stateChip(r);
    const label = t(run.mode === "switch" ? "facts.dirs.running.switch" : run.mode === "back" ? "facts.dirs.running.back" : "facts.dirs.running.import");
    return (
      <div className="flex flex-col">
        <Chip tone="info" icon="spinner">
          {run.mode === "import" ? t("facts.dirs.importing") : t("facts.dirs.state.switching")}
        </Chip>
        {run.mode === "switch" && run.step > 0 ? <ProgressBar inline label={label} value={run.step / run.of} valueText={t("facts.dirs.stepShort", { step: run.step, of: run.of })} /> : <ProgressBar inline label={label} />}
      </div>
    );
  };

  const columns: Column<DirView>[] = [
    {
      key: "name",
      label: t("facts.dirs.col.name"),
      grow: true,
      render: (r) => (
        <div className="flex min-w-0 flex-col">
          <span className="flex min-w-0 items-center gap-1">
            <span className="truncate">{r.name}</span>
            {r.noProject && (
              <span title={r.shownBy.length ? t("facts.dirs.shownBy", { names: r.shownBy.join(", ") }) : t("facts.dirs.shownByNone")}>
                <Chip variant="tag">{t("facts.dirs.noProject")}</Chip>
              </span>
            )}
          </span>
          <span className="ah-mono truncate text-text-secondary">{r.path}</span>
        </div>
      ),
    },
    { key: "org", label: t("facts.dirs.col.org"), width: 120, render: (r) => r.orgName },
    { key: "cards", label: t("facts.dirs.col.cards"), kind: "num", width: 64, render: (r) => String(r.cards) },
    { key: "facts", label: t("facts.dirs.col.facts"), kind: "num", width: 64, render: (r) => String(r.facts) },
    { key: "state", label: t("facts.dirs.col.state"), width: 140, render: stateOf },
    { key: "compare", label: t("facts.dirs.col.compare"), width: 220, render: compareOf },
    { key: "actions", label: t("facts.dirs.col.actions"), width: 150, render: actionsOf },
  ];

  return (
    <>
      <DataTable
        label={t("facts.dirs.label")}
        layoutKey="facts.directories"
        columns={columns}
        groups={groupsOf(rows)}
        rowKey={(r) => r.id}
        selectedId={selected}
        onSelect={setSelected}
        onOpen={() => undefined}
        active={false}
        fixed
        lines={2}
      />
      {importDialog}
      {dialog && dialog.mode !== "import" && dialogDir && <SwitchDialog dir={dialogDir} mode={dialog.mode} blocked={blockedOf(dialog.id)} onClose={() => setDialog(null)} />}
    </>
  );
}

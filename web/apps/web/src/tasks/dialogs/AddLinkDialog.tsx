import { useEffect, useId, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { Button } from "../../ui/Button";
import { Chip } from "../../ui/Chip";
import { Dialog } from "../../ui/Dialog";
import { SegmentedControl } from "../../ui/SegmentedControl";
import { InlineStatus, cx } from "../../ui/ui";
import { readinessTypes } from "../card/LinksPanel";
import { commit, reasonOf, withFreshRevision } from "../card/writes";
import type { AddLinkDialogMutation } from "./__generated__/AddLinkDialogMutation.graphql";
import type { AddLinkDialogSearchQuery } from "./__generated__/AddLinkDialogSearchQuery.graphql";

const kebab = /^[a-z][a-z0-9]*(-[a-z0-9]+)*$/;
const displayId = /^[A-Za-z][A-Za-z0-9]*-\d+$/;
export const linkSearchCap = 20;

const searchQuery = graphql`
  query AddLinkDialogSearchQuery($filter: TaskFilterInput!) {
    tasks(filter: $filter, first: 20) {
      edges {
        node {
          id
          displayId
          title
        }
      }
    }
  }
`;

const addMutation = graphql`
  mutation AddLinkDialogMutation($id: ID!, $revision: Long!, $other: String!, $type: String!, $outgoing: Boolean!) {
    addTaskLink(id: $id, revision: $revision, other: $other, type: $type, outgoing: $outgoing) {
      id
      revision
      isBlocked
      status
      blockedReason
      ...LinksPanel_task
    }
  }
`;

/** Adds with the task's revision: a stale one is sent again unasked. */
export function AddLinkDialog({ open, onClose, task }: { open: boolean; onClose: () => void; task: { id: string; revision: number; code: string } }) {
  const env = useRelayEnvironment();
  const otherId = useId();
  const typeId = useId();
  const [type, setType] = useState<string>(readinessTypes[0]);
  const [free, setFree] = useState("");
  const [outgoing, setOutgoing] = useState(true);
  const [query, setQuery] = useState("");
  const [picked, setPicked] = useState<string | null>(null);
  const [found, setFound] = useState<{ id: string; displayId: string; title: string }[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setType(readinessTypes[0]);
    setFree("");
    setOutgoing(true);
    setQuery("");
    setPicked(null);
    setFound(null);
    setError(null);
  }, [open]);

  useEffect(() => {
    const q = query.trim();
    if (!open || q === "" || displayId.test(q)) {
      setFound(null);
      return;
    }
    let live = true;
    const timer = setTimeout(() => {
      fetchQuery<AddLinkDialogSearchQuery>(env, searchQuery, { filter: { text: q, org: "ALL" } })
        .toPromise()
        .then(
          (d) =>
            live &&
            setFound(
              (d?.tasks.edges ?? [])
                .map((e) => e.node)
                .filter((n) => n.displayId !== task.code)
                .slice(0, linkSearchCap),
            ),
          () => live && setFound([]),
        );
    }, 250);
    return () => {
      live = false;
      clearTimeout(timer);
    };
  }, [env, open, query, task.code]);

  const chosenType = type === "" ? free.trim() : type;
  const other = picked ?? (displayId.test(query.trim()) ? query.trim().toUpperCase() : null);
  const typeOk = kebab.test(chosenType);
  const ready = typeOk && other !== null && !busy;

  const add = () => {
    if (!ready || other === null) return;
    setBusy(true);
    setError(null);
    withFreshRevision(env, task.id, task.revision, (revision) => commit<AddLinkDialogMutation>(env, addMutation, { id: task.id, revision, other, type: chosenType, outgoing })).then(
      () => {
        setBusy(false);
        onClose();
      },
      (e: unknown) => {
        setBusy(false);
        setError(t("tasksCard.links.failed", { reason: reasonOf(e) }));
      },
    );
  };

  return (
    <Dialog title={t("tasksCard.addLink.title", { code: task.code })} open={open} onClose={onClose} primary={{ label: t("tasksCard.addLink.confirm"), onPress: add, disabled: !ready, icon: "add" }}>
      <div className="flex flex-col gap-3">
        <div role="radiogroup" aria-label={t("tasksCard.addLink.type")} className="flex flex-col gap-1">
          {readinessTypes.map((r) => (
            <button key={r} type="button" role="radio" aria-checked={type === r} data-readiness className={cx("ah-links__row", type === r && "ah-links__row--current")} onClick={() => setType(r)}>
              <span className="ah-mono">{r}</span>
              <Chip icon="lock" title={t("tasksCard.addLink.readinessTip")}>
                {t("tasksCard.addLink.readiness")}
              </Chip>
            </button>
          ))}
          <button type="button" role="radio" aria-checked={type === ""} className={cx("ah-links__row", type === "" && "ah-links__row--current")} onClick={() => setType("")}>
            <span>{t("tasksCard.addLink.other")}</span>
          </button>
        </div>
        {type === "" && (
          <div className="ah-field">
            <label className="ah-field__label" htmlFor={typeId}>
              {t("tasksCard.addLink.other")}
            </label>
            <div className={cx("ah-input", free !== "" && !typeOk && "ah-input--invalid")}>
              <input id={typeId} className="ah-input__el ah-mono" value={free} onChange={(e) => setFree(e.target.value)} />
            </div>
            {free !== "" && !typeOk && <div className="ah-field__msg ah-field__msg--error">{t("tasksCard.addLink.badType")}</div>}
          </div>
        )}
        <SegmentedControl<"out" | "in">
          label={t("tasksCard.addLink.direction")}
          items={[
            { id: "out", label: t("tasksCard.addLink.outgoing", { code: task.code }) },
            { id: "in", label: t("tasksCard.addLink.incoming", { code: task.code }) },
          ]}
          value={outgoing ? "out" : "in"}
          onChange={(v) => setOutgoing(v === "out")}
        />
        <div className="ah-field">
          <label className="ah-field__label" htmlFor={otherId}>
            {t("tasksCard.addLink.task")}
          </label>
          <div className="ah-input">
            <input
              id={otherId}
              className="ah-input__el"
              value={query}
              onChange={(e) => {
                setQuery(e.target.value);
                setPicked(null);
              }}
            />
          </div>
        </div>
        {found !== null && found.length === 0 && <p className="ah-secondary">{t("tasksCard.addLink.noMatch")}</p>}
        {found !== null && found.length > 0 && (
          <div className="flex flex-col gap-1">
            {found.map((n) => (
              <Button key={n.id} small variant={picked === n.displayId ? "primary" : "ghost"} onClick={() => setPicked(n.displayId)}>
                {`${n.displayId} ${n.title}`}
              </Button>
            ))}
          </div>
        )}
        {other && <p className="ah-secondary">{t("tasksCard.addLink.picked", { code: other })}</p>}
        {error && <InlineStatus tone="error">{error}</InlineStatus>}
      </div>
    </Dialog>
  );
}

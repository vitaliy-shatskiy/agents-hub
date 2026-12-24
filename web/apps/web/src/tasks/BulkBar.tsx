import { WriteButton } from "../shell/WriteButton";
import { useId, useState } from "react";
import { Button as AriaButton, MenuTrigger, Popover } from "react-aria-components";
import { graphql, useRelayEnvironment } from "react-relay";
import { commitWrite, useWriteLock } from "../shell/readOnly";
import type { GraphQLTaggedNode, IEnvironment, MutationParameters } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { statusOrder, type DisplayStatus, type Priority as PriorityValue } from "@agentshub/core/tasks/vocab";
import { Button, lockedTip } from "../ui/Button";
import { MenuBody, type MenuEntry } from "../ui/ContextMenu";
import { Dialog } from "../ui/Dialog";
import { Icon, InlineStatus, type Tone } from "../ui/ui";
import type { BulkBarLabelMutation } from "./__generated__/BulkBarLabelMutation.graphql";
import type { BulkBarPriorityMutation } from "./__generated__/BulkBarPriorityMutation.graphql";
import type { TaskRow } from "./TaskList";
import { useStatusChange, type StatusTask } from "./useStatusChange";
import type { IconName } from "@agentshub/core/icons";

interface GqlError {
  message?: string;
  extensions?: { code?: unknown; stale?: { id?: unknown; displayId?: unknown }[] };
}

export class WriteError extends Error {
  constructor(readonly errors: GqlError[]) {
    super(errors[0]?.message ?? "graphql: write failed");
  }
}

export const errorsOf = (e: unknown): GqlError[] => (e instanceof WriteError ? e.errors : (((e as { source?: { errors?: unknown } })?.source?.errors as GqlError[] | undefined) ?? []));
export const codeIs = (e: unknown, code: string) => errorsOf(e).some((x) => x.extensions?.code === code);
export const reasonOf = (e: unknown) => errorsOf(e)[0]?.message ?? (e instanceof Error ? e.message : String(e));

/** GraphQL errors reject with a `WriteError`, or with Relay's own error carrying `source.errors`. */
export function commit<T extends MutationParameters>(env: IEnvironment, mutation: GraphQLTaggedNode, variables: T["variables"], optimisticResponse?: Record<string, unknown>): Promise<T["response"]> {
  return new Promise((resolve, reject) => {
    commitWrite<T>(env, {
      mutation,
      variables,
      optimisticResponse: optimisticResponse as never,
      onCompleted: (r, errors) => (errors?.length ? reject(new WriteError(errors as GqlError[])) : resolve(r)),
      onError: reject,
    });
  });
}

const priorityMutation = graphql`
  mutation BulkBarPriorityMutation($tasks: [TaskAtInput!]!, $priority: Priority!) {
    setTasksPriority(tasks: $tasks, priority: $priority) {
      id
      priority
      revision
      updatedAt
    }
  }
`;

const labelMutation = graphql`
  mutation BulkBarLabelMutation($tasks: [TaskAtInput!]!, $label: String!, $present: Boolean!) {
    setTasksLabel(tasks: $tasks, label: $label, present: $present) {
      id
      labels
      revision
      updatedAt
      waitingForOwner
    }
  }
`;

const priorities: readonly PriorityValue[] = ["P0", "P1", "P2", "P3", "P4"];
/** BLOCKED comes from links and DEFERRED needs a date: neither is offered for many tasks at once. */
const bulkStatuses = statusOrder.filter((s) => s !== "blocked" && s !== "deferred");

export const toStatusTask = (r: TaskRow): StatusTask => ({ id: r.id, code: r.code, revision: r.revision, status: r.status, stored: r.stored, isBlocked: r.isBlocked });

/** By display id when the hub sent it, else by the id of a selected row. */
export function staleCodes(e: unknown, tasks: TaskRow[]): string[] {
  const conflict = errorsOf(e).find((x) => x.extensions?.code === "CONFLICT");
  if (!conflict) return [];
  return (conflict.extensions?.stale ?? []).map((s) => (typeof s.displayId === "string" ? s.displayId : (tasks.find((x) => x.id === String(s.id))?.code ?? String(s.id))));
}

type Note = { tone: Tone; text: string } | null;

export interface BulkBarProps {
  tasks: TaskRow[];
  limit: number;
  overCap: boolean;
  onKeep: (ids: Set<string>) => void;
  refresh: (ids: string[]) => Promise<unknown>;
  onDuplicate: () => void;
}

function MenuButton({ label, items, onPick, disabled }: { label: string; items: { id: string; label: string; icon?: IconName }[]; onPick: (e: MenuEntry) => void; disabled?: boolean }) {
  const [open, setOpen] = useState(false);
  const lock = useWriteLock();
  // Locked, the button keeps its shape: the locked look changes the colour only.
  if (lock.locked)
    return (
      <button type="button" className="ah-btn ah-btn--sm ah-btn--locked" title={lockedTip(label, lock.locked)} aria-disabled="true" aria-description={lock.locked} data-locked="true" onClick={lock.tried}>
        <span className="ah-btn__label">{label}</span>
        <Icon name="chevron-down" size={12} />
      </button>
    );
  return (
    <MenuTrigger isOpen={open} onOpenChange={setOpen}>
      <AriaButton className="ah-btn ah-btn--sm" isDisabled={disabled}>
        <span className="ah-btn__label">{label}</span>
        <Icon name="chevron-down" size={12} />
      </AriaButton>
      <Popover className="ah-overlay" placement="bottom start" offset={4}>
        <MenuBody
          items={items}
          label={label}
          onPick={(entry) => {
            setOpen(false);
            onPick(entry);
          }}
        />
      </Popover>
    </MenuTrigger>
  );
}

/** A stale pair changes nothing and is named; the selection stays when a write did not go through. */
export function BulkBar({ tasks, limit, overCap, onKeep, refresh, onDuplicate }: BulkBarProps) {
  const env = useRelayEnvironment();
  const status = useStatusChange();
  const [note, setNote] = useState<Note>(null);
  const [busy, setBusy] = useState(false);
  const [labelMode, setLabelMode] = useState<"add" | "remove" | null>(null);
  const [labelText, setLabelText] = useState("");
  const labelId = useId();

  const pairs = () => tasks.map((x) => ({ id: x.id, revision: x.revision }));
  const codes = (ids: string[]) => ids.join(", ");

  const stale = async (names: string[]) => {
    setNote({ tone: "warning", text: t(names.length === 1 ? "tasksList.bulk.stale" : "tasksList.bulk.staleMany", { ids: codes(names) }) });
    await refresh(tasks.filter((x) => names.includes(x.code)).map((x) => x.id));
  };

  const guarded = async (op: () => Promise<void>) => {
    if (busy) return;
    setBusy(true);
    setNote(null);
    try {
      await op();
    } finally {
      setBusy(false);
    }
  };

  const setStatus = (to: DisplayStatus) =>
    guarded(async () => {
      const r = await status.changeMany(tasks.map(toStatusTask), to);
      if (r.stale.length > 0) return stale(r.stale);
      if (r.failed) return;
      if (r.refused.length > 0) {
        setNote({ tone: "warning", text: t("tasksList.bulk.refused", { ids: codes(r.refused), why: t("tasksList.bulk.refusedWhy") }) });
        onKeep(new Set(tasks.filter((x) => r.refused.includes(x.code)).map((x) => x.id)));
        return;
      }
      onKeep(new Set());
    });

  const write = async (op: () => Promise<unknown>) => {
    try {
      await op();
      onKeep(new Set());
    } catch (e) {
      const names = staleCodes(e, tasks);
      if (names.length > 0) return stale(names);
      setNote({ tone: "error", text: t("tasksList.bulk.failed", { reason: reasonOf(e) }) });
    }
  };

  const setPriority = (priority: PriorityValue) => guarded(() => write(() => commit<BulkBarPriorityMutation>(env, priorityMutation, { tasks: pairs(), priority })));

  const setLabel = (label: string, present: boolean) => guarded(() => write(() => commit<BulkBarLabelMutation>(env, labelMutation, { tasks: pairs(), label, present })));

  const pressLabel = () => {
    const label = labelText.trim();
    if (!label || labelMode === null) return;
    const present = labelMode === "add";
    setLabelMode(null);
    setLabelText("");
    void setLabel(label, present);
  };

  return (
    <div role="toolbar" aria-label={t("tasksList.bulk.label")} className="flex flex-wrap items-center gap-2">
      <span>{t("tasksList.bulk.count", { n: tasks.length })}</span>
      <MenuButton label={t("tasksList.bulk.status")} items={bulkStatuses.map((s) => ({ id: s, label: t(`uiList.status.${s}`) }))} onPick={(e) => void setStatus(e.id as DisplayStatus)} disabled={busy} />
      <MenuButton label={t("tasksList.bulk.priority")} items={priorities.map((p) => ({ id: p, label: p }))} onPick={(e) => void setPriority(e.id as PriorityValue)} disabled={busy} />
      <WriteButton small onClick={() => setLabelMode("add")} disabled={busy}>
        {t("tasksList.bulk.addLabel")}
      </WriteButton>
      <WriteButton small onClick={() => setLabelMode("remove")} disabled={busy}>
        {t("tasksList.bulk.removeLabel")}
      </WriteButton>
      {!(tasks.length === 1 && (tasks[0]!.stored === "done" || tasks[0]!.stored === "dropped")) && (
        <WriteButton small kbd="Ctrl D" onClick={onDuplicate} disabled={busy || tasks.length !== 1}>
          {t("tasksList.bulk.duplicate")}
        </WriteButton>
      )}
      <WriteButton small variant="danger" onClick={() => void setStatus("dropped")} disabled={busy}>
        {t("tasksList.bulk.drop")}
      </WriteButton>
      <Button small variant="ghost" onClick={() => onKeep(new Set())}>
        {t("tasksList.bulk.clear")}
      </Button>
      {overCap && <InlineStatus tone="warning">{t("tasksList.bulk.limit", { n: limit })}</InlineStatus>}
      {note && <InlineStatus tone={note.tone}>{note.text}</InlineStatus>}
      <Dialog
        title={labelMode === "remove" ? t("tasksList.bulk.labelTitleRemove") : t("tasksList.bulk.labelTitleAdd")}
        open={labelMode !== null}
        onClose={() => setLabelMode(null)}
        primary={{ label: labelMode === "remove" ? t("tasksList.bulk.labelRemove") : t("tasksList.bulk.labelAdd"), onPress: pressLabel, disabled: labelText.trim() === "" }}
      >
        <label htmlFor={labelId}>{t("tasksList.bulk.labelName")}</label>
        <div className="ah-input">
          <input
            id={labelId}
            className="ah-input__el ah-mono"
            value={labelText}
            autoFocus
            onChange={(e) => setLabelText(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") {
                e.preventDefault();
                pressLabel();
              }
            }}
          />
        </div>
      </Dialog>
    </div>
  );
}

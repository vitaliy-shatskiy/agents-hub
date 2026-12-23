import { WriteButton } from "../shell/WriteButton";
import { refuseWriteKey, useWriteLock } from "../shell/readOnly";
import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime } from "@agentshub/core/format/dates";
import type { ScreenSlots } from "../shell/screen";
import { useEditsOn } from "../shell/AppShell";
import { Chip } from "../ui/Chip";
import { DataTable, type Column } from "../ui/DataTable";
import { Dialog } from "../ui/Dialog";
import { Inspector } from "../ui/Inspector";
import { EmptyState } from "../ui/EmptyState";
import { FooterLine } from "../ui/ShortcutHints";
import { ToolWindow } from "../ui/ToolWindow";
import { RightStripe } from "../shell/RightTools";
import { Icon, InlineStatus, type Tone } from "../ui/ui";
import { AddPasskeyDialog } from "./AddPasskeyDialog";
import type { PasskeyRow, PasskeysApi } from "./passkeysApi";
import { removePasskey } from "./removePasskey";
import type { StepState } from "../auth/stepUp";

const nameOf = (p: { name: string | null }) => p.name ?? t("settings.unnamed");
const when = (iso: string | null) => (iso ? formatDateTime(new Date(iso)) : t("settings.never"));
const whenCell = (iso: string | null) => (iso ? when(iso) : <span className="ah-secondary ah-settings__never">{when(iso)}</span>);

function withCode(key: Parameters<typeof t>[0], slot: string, value: string) {
  const [before, after = ""] = t(key, { [slot]: "\u0000" }).split("\u0000");
  return (
    <>
      {before}
      <code className="ah-settings__code">{value}</code>
      {after}
    </>
  );
}

export function countLine(passkeys: number, hostnames: number) {
  return t("settings.count", {
    passkeys: passkeys === 1 ? t("settings.passkeyOne") : t("settings.passkeyMany", { n: passkeys }),
    hostnames: hostnames === 1 ? t("settings.hostnameOne") : t("settings.hostnameMany", { n: hostnames }),
  });
}

const columns: Column<PasskeyRow>[] = [
  {
    key: "name",
    label: t("settings.colName"),
    grow: true,
    strong: true,
    render: (p) => (
      <span className="flex min-w-0 items-center gap-2">
        <span className="truncate">{nameOf(p)}</span>
        {p.thisSession && <Chip icon={false}>{t("settings.thisSession")}</Chip>}
      </span>
    ),
  },
  { key: "hostname", label: t("settings.colHostname"), kind: "mono", width: 220, render: (p) => p.hostname },
  { key: "created", label: t("settings.colCreated"), kind: "mono", width: 150, render: (p) => when(p.createdAt) },
  { key: "lastUsed", label: t("settings.colLastUsed"), kind: "mono", width: 150, render: (p) => whenCell(p.lastUsedAt) },
];

type Said = { tone: Tone; text: string } | null;

const removeLine: Partial<Record<StepState, { tone: Tone; busy?: boolean; key: Parameters<typeof t>[0] }>> = {
  waiting: { tone: "info", busy: true, key: "settings.waiting" },
  cancelled: { tone: "neutral", key: "settings.cancelled" },
  refused: { tone: "error", key: "settings.notAccepted" },
  failed: { tone: "error", key: "settings.removeFailed" },
};

export function PasskeysPage({ api, children }: { api: PasskeysApi; children: (slots: Omit<ScreenSlots, "left">) => ReactNode }) {
  const editsOn = useEditsOn();
  const lock = useWriteLock();
  const [list, setList] = useState<{ items: PasskeyRow[]; hostnames: number } | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [said, setSaid] = useState<Said>(null);
  const [addOpen, setAddOpen] = useState(false);
  const [adding, setAdding] = useState(false);
  const [target, setTarget] = useState<PasskeyRow | null>(null);
  const [removeState, setRemoveState] = useState<StepState>("idle");
  const [inspectorOpen, setInspectorOpen] = useState(true);
  const removing = useRef<AbortController | null>(null);

  const load = useCallback(async () => {
    try {
      const next = await api.list();
      setList(next);
      setLoadFailed(false);
      return next;
    } catch {
      setLoadFailed(true);
      return null;
    }
  }, [api]);
  useEffect(() => void load(), [load]);

  const items = list?.items ?? [];
  const selected = items.find((p) => p.id === selectedId) ?? null;
  // Identity keeps one passkey ceremony per browser, so no second one starts.
  const busy = adding || addOpen || target !== null;
  const canAdd = editsOn && !busy;
  const canRemove = (p: PasskeyRow | null): p is PasskeyRow => p !== null && p.removable && editsOn && !busy;

  const openAdd = () => {
    if (!canAdd) return;
    setSaid(null);
    setAddOpen(true);
  };
  const openRemove = (p: PasskeyRow | null) => {
    if (!canRemove(p)) return;
    setRemoveState("idle");
    setTarget(p);
  };

  const latest = useRef({ openAdd, openRemove, selected });
  latest.current = { openAdd, openRemove, selected };
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const el = e.target as Element | null;
      if (el?.closest?.("input, textarea, select, [contenteditable=true]")) return;
      if (e.key === "Insert" && e.altKey && !e.ctrlKey && !e.metaKey) {
        if (refuseWriteKey(e)) return;
        e.preventDefault();
        latest.current.openAdd();
      } else if (e.key === "Delete" && !e.altKey && !e.ctrlKey && !e.metaKey && !e.shiftKey) {
        if (refuseWriteKey(e)) return;
        e.preventDefault();
        latest.current.openRemove(latest.current.selected);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  const closeRemove = () => {
    if (removing.current) {
      removing.current.abort();
      return;
    }
    setTarget(null);
  };
  const confirmRemove = async () => {
    if (!target) return;
    const ctl = new AbortController();
    removing.current = ctl;
    const removed = await removePasskey(target, setRemoveState, { remove: api.remove, signal: ctl.signal });
    removing.current = null;
    if (!removed) return;
    setTarget(null);
    setSelectedId(null);
    const vars = { name: nameOf(removed), hostname: removed.hostname };
    setSaid({ tone: "success", text: t(removed.thisSession ? "settings.removedStay" : "settings.removed", vars) });
    await load();
  };

  const onAdded = async () => {
    const before = new Set(items.map((p) => p.id));
    setAddOpen(false);
    const next = await load();
    const fresh = next?.items.find((p) => !before.has(p.id));
    setSaid({ tone: "success", text: fresh ? t("settings.added", { name: nameOf(fresh), hostname: fresh.hostname }) : t("settings.addedPlain") });
  };
  const onAddClosed = () => {
    setAddOpen(false);
    setSaid({ tone: "neutral", text: t("settings.cancelled") });
  };

  const lastOfHost = selected && !selected.removable ? t("settings.lastOfHost", { hostname: selected.hostname }) : null;
  const line = removeLine[removeState];
  const count = list ? countLine(items.length, list.hostnames) : null;
  const session = items.find((p) => p.thisSession) ?? null;
  // Write keys are hinted only where they act.
  const writes = lock.locked === null && editsOn;
  const hints = [
    { keys: "↑ ↓", label: t("settings.hintSelect") },
    ...(writes ? [{ keys: t("settings.addKey"), label: t("settings.hintAdd") }] : []),
    ...(writes && canRemove(selected) ? [{ keys: t("settings.removeKey"), label: t("settings.hintRemove") }] : []),
  ];

  const main = (
    <section className="ah-island min-w-0 flex-1" aria-labelledby="main-title">
      <header className="ah-island__header">
        <h2 className="ah-island__title" id="main-title">
          {t("settings.passkeys")}
        </h2>
      </header>
      <div className="ah-settings__bar">
        <span className="ah-secondary">{count ?? t("settings.loading")}</span>
        <div className="ah-settings__actions">
          {said && <InlineStatus tone={said.tone}>{said.text}</InlineStatus>}
          <WriteButton variant="primary" icon="permission" kbd={t("settings.addKey")} disabled={!canAdd} onClick={openAdd}>
            {t("settings.add")}
          </WriteButton>
        </div>
      </div>
      <div className="ah-island__body ah-settings__body">
        <p className="ah-secondary ah-settings__text">{withCode("settings.binds", "hostname", window.location.hostname)}</p>
        {loadFailed && <InlineStatus tone="error">{t("settings.loadFailed")}</InlineStatus>}
        <div className="ah-settings__table">
          <DataTable<PasskeyRow> label={t("settings.passkeys")} layoutKey="settings.passkeys" columns={columns} rows={items} rowKey={(p) => p.id} selectedId={selectedId} onSelect={setSelectedId} onOpen={(p) => setSelectedId(p.id)} active />
        </div>
        <div className="ah-secondary ah-settings__note">
          <Icon name="info" />
          <span>{withCode("settings.lastNote", "command", t("settings.enroll"))}</span>
        </div>
      </div>
      <footer className="ah-island__footer">
        <FooterLine text={count && session ? t("settings.signedInWith", { count, name: nameOf(session), hostname: session.hostname }) : count} hints={hints} />
      </footer>
      <AddPasskeyDialog open={addOpen} onClose={onAddClosed} onAdded={() => void onAdded()} onBusy={setAdding} />
      {target && (
        <Dialog
          title={t("settings.removeTitle", { name: nameOf(target) })}
          open
          onClose={closeRemove}
          danger
          initialFocus="cancel"
          primary={{ label: t("settings.removeWith"), icon: "permission", onPress: () => void confirmRemove(), disabled: removeState === "waiting" }}
          footerStart={
            line ? (
              <InlineStatus tone={line.tone} busy={line.busy}>
                {t(line.key)}
              </InlineStatus>
            ) : undefined
          }
        >
          <dl className="ah-props">
            <dt>{t("settings.colName")}</dt>
            <dd>{nameOf(target)}</dd>
            <dt>{t("settings.colHostname")}</dt>
            <dd className="ah-mono">{target.hostname}</dd>
            <dt>{t("settings.colLastUsed")}</dt>
            <dd className="ah-mono">{when(target.lastUsedAt)}</dd>
          </dl>
          <p className="mt-3">{t("settings.removeLoses")}</p>
          {target.thisSession && <p>{t("settings.staySignedIn")}</p>}
        </Dialog>
      )}
    </section>
  );

  const tools = [{ id: "inspector", icon: "info" as const, label: t("settings.inspector"), open: inspectorOpen, onOpen: setInspectorOpen }];
  const right = (
    <div className={inspectorOpen ? "ah-right" : "ah-right ah-right--closed"} data-right-column="">
      {inspectorOpen && (
        <div className="ah-right__panes">
          <ToolWindow
            title={t("settings.inspector")}
            footer={
              selected ? (
                <span title={lastOfHost ?? undefined}>
                  <WriteButton variant="danger" icon="trash" kbd={t("settings.removeKey")} disabled={!canRemove(selected)} onClick={() => openRemove(selected)}>
                    {t("settings.remove")}
                  </WriteButton>
                </span>
              ) : undefined
            }
          >
            {selected ? (
              <Inspector title={nameOf(selected)}>
                <div className="ah-inspector__section">
                  {selected.thisSession && (
                    <div>
                      <Chip icon={false}>{t("settings.thisSession")}</Chip>
                    </div>
                  )}
                  <dl className="ah-props">
                    <dt>{t("settings.colHostname")}</dt>
                    <dd className="ah-mono">{selected.hostname}</dd>
                    <dt>{t("settings.colCreated")}</dt>
                    <dd className="ah-mono">{when(selected.createdAt)}</dd>
                    <dt>{t("settings.colLastUsed")}</dt>
                    <dd className={selected.lastUsedAt ? "ah-mono" : undefined}>{when(selected.lastUsedAt)}</dd>
                  </dl>
                </div>
                {lastOfHost && (
                  <div className="ah-inspector__section">
                    <p className="ah-secondary">{lastOfHost}</p>
                  </div>
                )}
              </Inspector>
            ) : (
              <EmptyState icon="permission" title={t("settings.noneSelected")}>
                {t("settings.noneSelectedText")}
              </EmptyState>
            )}
          </ToolWindow>
        </div>
      )}
      <RightStripe tools={tools} />
    </div>
  );

  return children({ main, right });
}

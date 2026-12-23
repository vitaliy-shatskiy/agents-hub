import { useEffect, useMemo, useState, type ComponentType } from "react";
import { t } from "@agentshub/core/i18n/t";
import { navigate, placeOf, placesOn, type Place } from "../routes";
import { newSession, reachable, saves, session, useStore } from "../state";
import { signOut } from "../auth/passkey";
import { SessionExpiredBanner } from "../auth/SessionExpiredBanner";
import { AgentsOffScreen } from "../agents/AgentsOffScreen";
import { AgentsScreen } from "../agents/AgentsScreen";
import { AtlasScreen } from "../atlas/AtlasScreen";
import { GraphScreen } from "../graph/GraphScreen";
import { SettingsScreen } from "../settings/SettingsScreen";
import { TasksScreen } from "../tasks/TasksScreen";
import { FactsScreen } from "../facts/FactsScreen";
import { formatTime } from "@agentshub/core/format/dates";
import { Banner, Icon } from "../ui/ui";
import { readOnlySession, setReadOnly } from "./readOnly";
import { noLink, ReadOnlyItem } from "./ReadOnlyItem";
import { AppShell } from "./AppShell";
import { CommandPalette, type PaletteGroup } from "./CommandPalette";
import { ConnectionBanner } from "./ConnectionBanner";
import { EcoItem } from "./EcoItem";
import { HubStatusPopover } from "./HubStatusPopover";
import { NotFoundScreen } from "./NotFoundScreen";
import { opensPalette, paletteSources, registeredGroups } from "./palette";
import { usePaletteFound } from "./paletteFound";
import type { ScreenProps } from "./screen";
import { projectCap, useShellData } from "./ShellData";
import { StatusBar, statusItems } from "./StatusBar";
import { setTheme } from "./theme";
import { Toolbar } from "./Toolbar";
import { closeToast, toast, toasts } from "./toasts";
import { ToolStripe } from "./ToolStripe";
import { UndoHost } from "../undo/UndoHost";

/** Changes once a minute: countdowns never tick by the second. */
function useMinute() {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), 60_000);
    return () => window.clearInterval(timer);
  }, []);
  return now;
}

/** No answer means unreachable (the banner). */
export function probeHub() {
  fetch("/healthz", { cache: "no-store" }).then(
    (r) => reachable.set(r.ok),
    () => reachable.set(false),
  );
}

export function screenFor(place: Place): ComponentType<ScreenProps> {
  switch (place.id) {
    case "tasks":
      return TasksScreen;
    case "facts":
      return FactsScreen;
    case "settings":
      return SettingsScreen;
    case "graph":
      return GraphScreen;
    case "atlas":
      return AtlasScreen;
    case "agents":
      return AgentsScreen;
    case "unknown":
      return NotFoundScreen;
  }
}

/** A page with no session goes to the sign-in and comes back to its own path (D122). */
export function Shell({ location }: { location: string }) {
  const s = useStore(session);
  const ro = useStore(readOnlySession);
  const up = useStore(reachable);
  const now = useMinute();
  const { shell, status, loadedAt, refresh, boot } = useShellData();
  const [paletteOpen, setPaletteOpen] = useState(false);
  const [query, setQuery] = useState("");
  const toastList = useStore(toasts);
  const registered = useStore(paletteSources);
  const found = usePaletteFound(paletteOpen ? query : "");
  const agentUsageEnabled = shell?.agentUsageEnabled ?? false;
  const offered = useMemo(() => placesOn({ agentUsageEnabled }), [agentUsageEnabled]);

  /** The waiting Saves of this session go with it; a hub that does not answer changes nothing. */
  const endSession = () => {
    signOut().then(
      () => {
        saves.clear();
        session.set("unknown");
        navigate("/signin", true);
      },
      () => {
        probeHub();
        toast({ tone: "error", title: t("session.signOut"), text: t("signout.failed") });
      },
    );
  };

  const readOnlyUntil = shell?.viewer?.readOnlyUntil ?? null;
  useEffect(() => setReadOnly(readOnlyUntil, now), [readOnlyUntil, now]);

  useEffect(() => {
    if (s === "signedOut") navigate(`/signin?next=${encodeURIComponent(location)}`, true);
  }, [s, location]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (opensPalette(e)) {
        e.preventDefault();
        setPaletteOpen(true);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  const groups = useMemo<PaletteGroup[]>(() => {
    const projects = shell?.projects;
    return [
      {
        title: t("palette.places"),
        items: offered.map((p, i) => ({ id: `go:${p.id}`, label: t(p.label), icon: p.icon, kbd: t("key.alt", { n: i + 1 }), run: () => navigate(p.path) })),
      },
      {
        title: t("palette.commands"),
        items: [
          { id: "theme:system", label: t("palette.theme", { name: t("theme.system") }), icon: "settings", run: () => setTheme("system") },
          { id: "theme:light", label: t("palette.theme", { name: t("theme.light") }), icon: "settings", run: () => setTheme("light") },
          { id: "theme:dark", label: t("palette.theme", { name: t("theme.dark") }), icon: "settings", run: () => setTheme("dark") },
          { id: "signout", label: t("session.signOut"), icon: "exit", run: endSession },
        ],
      },
      {
        title: projects?.pageInfo.hasNextPage ? t("palette.projectsCapped", { n: projectCap }) : t("palette.projects"),
        items: (projects?.edges ?? []).map(({ node }) => ({
          id: `project:${node.key}`,
          label: node.name,
          hint: node.key,
          icon: "project",
          run: () => navigate(`/tasks?project=${encodeURIComponent(node.key)}`),
        })),
      },
      ...registeredGroups(registered, query),
      ...found,
    ];
  }, [shell, offered, registered, query, found]);

  if (!shell || (s !== "signedIn" && s !== "expired")) return null;

  const place = placeOf(location);
  const Screen = place.id === "agents" && !agentUsageEnabled ? AgentsOffScreen : screenFor(place);
  /** Only the pressed Saves are sent (D120). */
  const onSignedIn = async () => {
    newSession("signedIn");
    try {
      const { sent, reopened, failed } = await saves.resume();
      const open = saves.stillOpen();
      const lines = [
        sent.length === 1 ? t("saves.one", { names: sent[0]! }) : sent.length > 1 ? t("saves.many", { n: sent.length, names: sent.join(", ") }) : "",
        open.length > 0 ? t("saves.stillOpen", { names: open.join(", ") }) : "",
        reopened.length > 0 ? t("tasksCard.edit.reopenedToast", { names: reopened.join(", ") }) : "",
      ].filter(Boolean);
      if (lines.length > 0) toast({ tone: sent.length > 0 ? "success" : "info", title: t("saves.title"), text: lines.join(" ") });
      if (failed.length > 0) toast({ tone: "error", title: t("saves.failedTitle"), text: t("saves.failed", { names: failed.map((f) => f.label).join(", ") }) });
    } finally {
      void refresh();
    }
  };
  const problem = statusItems(status, up, now).left[0] ?? null;

  return (
    <Screen place={place}>
      {(slots) => (
        <AppShell
          editsOn={up}
          toolbar={
            <Toolbar
              viewer={shell.viewer?.name ?? ""}
              agent={!!shell.viewer?.readOnlyUntil}
              marker={ro && <ReadOnlyItem until={ro.until} ended={ro.ended} agent={shell.viewer?.name ?? ""} now={now} link={shell.viewer ?? noLink} />}
              modes={<EcoItem eco={status?.eco ?? null} now={now} />}
              hubStatus={<HubStatusPopover status={status} problem={problem} />}
              onSearch={() => setPaletteOpen(true)}
              onSignOut={endSession}
            />
          }
          banner={
            !up ? (
              <ConnectionBanner
                loadedAt={loadedAt ?? now}
                onRetry={() => {
                  probeHub();
                  void boot();
                }}
              />
            ) : ro?.ended ? (
              <Banner tone="info" window>
                <strong>{t("shell.readOnly.bannerTitle", { time: formatTime(ro.until) })}</strong> {t("shell.readOnly.bannerText")}
              </Banner>
            ) : s === "expired" ? (
              <SessionExpiredBanner onSignedIn={() => void onSignedIn().catch(() => undefined)} />
            ) : null
          }
          stripe={<ToolStripe active={place.id} places={offered} />}
          left={slots.left}
          main={slots.main}
          right={slots.right}
          statusBar={<StatusBar status={status} reachable={up} now={now} />}
        >
          <CommandPalette open={paletteOpen} onOpenChange={setPaletteOpen} query={query} onQuery={setQuery} groups={groups} />
          <UndoHost />
          {toastList.length > 0 && (
            <div className="ah-toasts">
              {toastList.map((x) => (
                <div key={x.id} className={`ah-toast ah-toast--${x.tone}`} role={x.tone === "error" ? "alert" : "status"}>
                  <span className="ah-toast__icon">
                    <Icon name={x.tone === "error" ? "exception" : x.tone === "success" ? "success" : "info-filled"} />
                  </span>
                  <div className="ah-toast__body">
                    <div className="ah-toast__title">{x.title}</div>
                    <div className="ah-toast__text">{x.text}</div>
                  </div>
                  <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon ah-btn--sm" aria-label={t("common.close")} onClick={() => closeToast(x.id)}>
                    <Icon name="close" />
                  </button>
                </div>
              ))}
            </div>
          )}
        </AppShell>
      )}
    </Screen>
  );
}

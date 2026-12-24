import { store, useStore } from "./state";
import { SignInPage } from "./auth/SignInPage";
import { EnrollPage } from "./auth/EnrollPage";
import { linkRefusal, LinkRefusedPage } from "./auth/LinkRefusedPage";
import { Shell } from "./shell/Shell";

const here = () => window.location.pathname + window.location.search;

export const location$ = store(here());
window.addEventListener("popstate", () => location$.set(here()));

/** No reload. The current location is never pushed again: Back would land on the same page. */
export function navigate(to: string, replace = false) {
  const next = new URL(to, window.location.href);
  const same = next.pathname + next.search === here();
  history[replace || same ? "replaceState" : "pushState"](null, "", to);
  location$.set(here());
}

/** Back and Forward stay the browser's wherever the focus is: page handlers must not cancel them. The browser
 * navigates itself, so history is not called (it would step twice). */
const historyButtons = new Set([3, 4]);
const onHistoryKey = (e: KeyboardEvent) => {
  if (e.altKey && !e.ctrlKey && !e.metaKey && !e.shiftKey && (e.key === "ArrowLeft" || e.key === "ArrowRight")) e.stopImmediatePropagation();
};
const onHistoryButton = (e: MouseEvent) => {
  if (historyButtons.has(e.button)) e.stopImmediatePropagation();
};
window.addEventListener("keydown", onHistoryKey, { capture: true });
for (const type of ["pointerdown", "pointerup", "mousedown", "mouseup", "auxclick"]) window.addEventListener(type, onHistoryButton as EventListener, { capture: true });

/** D117: only places that work today. Board is a view of Tasks, not a place of its own. */
export const places = [
  { id: "tasks", path: "/tasks", label: "nav.tasks", icon: "task" },
  { id: "facts", path: "/facts", label: "nav.facts", icon: "bookmark" },
  { id: "graph", path: "/graph", label: "nav.graph", icon: "branches" },
  { id: "atlas", path: "/atlas", label: "nav.atlas", icon: "services" },
  { id: "agents", path: "/agents", label: "nav.agents", icon: "agents" },
] as const;

export const settingsPlace = { id: "settings", path: "/settings", label: "nav.settings", icon: "settings" } as const;

/** Any address no screen has. */
export const unknownPlace = { id: "unknown", path: "", label: "notFound.label", icon: "help" } as const;

export type Place = (typeof places)[number] | typeof settingsPlace | typeof unknownPlace;

/** The places a hub offers: Agents only with a usage snapshot configured. The rest keep their Alt+digit, Agents is last. */
export const placesOn = (hub: { agentUsageEnabled: boolean }) => places.filter((p) => p.id !== "agents" || hub.agentUsageEnabled);

export function placeOf(loc: string): Place {
  const [path] = loc.split("?");
  if (path === settingsPlace.path || path!.startsWith(settingsPlace.path + "/")) return settingsPlace;
  if (path === "/") return places[0];
  return places.find((p) => path === p.path || path!.startsWith(p.path + "/")) ?? unknownPlace;
}

export function App() {
  const loc = useStore(location$);
  const path = loc.split("?")[0];
  if (path === "/signin") return <SignInPage />;
  if (path === "/enroll") return <EnrollPage />;
  if (path === "/signin-link") {
    const reason = linkRefusal();
    return reason ? <LinkRefusedPage reason={reason} /> : <SignInPage />;
  }
  return <Shell location={loc} />;
}

/** Every UI string (D113); `{name}` is a placeholder. */
import { agents } from "./en.agents";
import { atlas } from "./en.atlas";
import { atlasAsof } from "./en.atlas-asof";
import { atlasFrame } from "./en.atlas-frame";
import { atlasMaps } from "./en.atlas-maps";
import { atlasProject } from "./en.atlas-project";
import { atlasTables } from "./en.atlas-tables";
import { diagram } from "./en.diagram";
import { facts } from "./en.facts";
import { graph } from "./en.graph";
import { graphAsof } from "./en.graph-asof";
import { graphFrame } from "./en.graph-frame";
import { graphInspector } from "./en.graph-inspector";
import { graphPath } from "./en.graph-path";
import { graphSnippet } from "./en.graph-snippet";
import { settings } from "./en.settings";
import { shell } from "./en.shell";
import { tasksActivity } from "./en.tasks-activity";
import { tasksBoard } from "./en.tasks-board";
import { tasksCard } from "./en.tasks-card";
import { tasksCore } from "./en.tasks-core";
import { tasksFrame } from "./en.tasks-frame";
import { tasksList } from "./en.tasks-list";
import { tasksWaiting } from "./en.tasks-waiting";
import { uiAtlas } from "./en.ui-atlas";
import { uiAtlasDiagrams } from "./en.ui-atlas-diagrams";
import { uiFrame } from "./en.ui-frame";
import { uiList } from "./en.ui-list";
import { uiRecord } from "./en.ui-record";
import { undo } from "./en.undo";

export const base = {
  "app.title": "Agents Hub",
  "list.count": "{shown} of {total}",
  "relative.now": "just now",
  "relative.minutes": "{n} min ago",
  "relative.hours": "{n} h ago",
  "duration.hm": "{h} h {m} min",
  "duration.m": "{m} min",
  "common.cancel": "Cancel",
  "common.retry": "Retry",
  "common.copy": "Copy",
  "common.copied": "Copied",
  "common.notCopied": "Not copied",
  "common.notCopiedTip": "The browser did not allow the copy: select the text and press Ctrl+C",
  "common.copiedStatus": "Copied to the clipboard",
  "common.notCopiedStatus": "Not copied: the browser blocked the clipboard",
  "common.close": "Close",
  "key.esc": "Esc",
  "key.up": "Up",
  "key.down": "Down",
  "key.enter": "Enter",
  "key.palette": "Ctrl K",
  "key.alt": "Alt+{n}",
  "a11y.withDetail": "{label}, {detail}",
  "a11y.locked": "{label} - {why}",

  "nav.label": "Tool windows",
  "nav.tasks": "Tasks",
  "nav.facts": "Facts",
  "nav.graph": "Graph",
  "nav.atlas": "Atlas",
  "nav.agents": "Agents",
  "nav.settings": "Settings",

  "notFound.label": "Page not found",
  "notFound.title": "There is no page at this address",
  "notFound.back": "Open Tasks",

  "theme.group": "Theme",
  "theme.system": "System",
  "theme.systemNow": "System ({theme} now)",
  "theme.light": "Light",
  "theme.dark": "Dark",
  "theme.lightWord": "light",
  "theme.darkWord": "dark",
  "theme.resetLayout": "Reset layout",

  "toolbar.label": "Main toolbar",
  "toolbar.search": "Search tasks, facts and graph",
  "toolbar.searchLabel": "Search",
  "session.menu": "Signed in as {name}",
  "session.agent": "Agent {name}, read-only",
  "session.signOut": "Sign out",

  "hub.title": "Hub",
  "hub.version": "Version",
  "hub.backup": "Last verified backup",
  "hub.none": "none",
  "hub.queued": "Queued writes",
  "hub.rejected": "Rejected writes",
  "hub.workers": "Workers",
  "hub.worker": "{name}: {state}",
  "hub.awake": "awake",
  "hub.asleep": "asleep",
  "hub.unreachable": "Hub unreachable",

  "status.backup": "Backup {at}, verified",
  "status.backupOverdue": "Backup overdue",
  "status.noBackup": "No verified backup",
  "status.queued": "{n} writes queued",
  "status.queuedOne": "1 write queued",
  "status.rejected": "{n} writes rejected",
  "status.rejectedOne": "1 write rejected",
  "status.disconnected": "Disconnected",

  "banner.unreachable": "Hub unreachable - showing data as of {time}. Edits are off until it answers.",
  "banner.signedOut": "Signed out - sign in to save changes",
  "banner.signIn": "Sign in with passkey",
  "banner.waiting": "Confirm in Windows Hello...",
  "banner.refused": "Passkey not accepted. Try again, or register one with aghub site enroll in an elevated terminal.",
  "saves.title": "Saved",
  "saves.one": "One change waited and is saved: {names}.",
  "saves.many": "{n} changes waited and are saved: {names}.",
  "saves.stillOpen": "Still open, not saved: {names}.",
  "saves.failedTitle": "Not saved",
  "saves.failed": "{names} could not be saved. Open it and save again.",
  "signout.failed": "Not signed out: the hub does not answer.",

  "eco.label": "Eco until {time}",
  "eco.labelOn": "Eco on",
  "eco.title": "Eco mode",
  "eco.countdown": "Eco ends at {time}, in {left}",
  "eco.countdownOpen": "Eco is on until the flag changes",
  "eco.restricts": "The hub keeps working. Only an emergency stops the embedding of new facts.",
  "eco.ends": "Ends",
  "eco.started": "Started",
  "eco.in": "in {left}",
  "eco.untilChange": "when the flag changes",
  "eco.note": "Switched outside the site - end it where it was started.",

  "palette.label": "Command palette",
  "palette.placeholder": "Type a command, a place or a project",
  "palette.commands": "Commands",
  "palette.places": "Go to",
  "palette.projects": "Projects",
  "palette.projectsCapped": "Projects - the first {n}",
  "palette.theme": "Theme: {name}",
  "palette.empty": "Nothing matches",
  "palette.move": "move",
  "palette.run": "run",
  "palette.close": "close",

  "signin.title": "Sign in with your passkey",
  "signin.button": "Sign in with passkey",
  "signin.waiting": "Confirm in Windows Hello...",
  "signin.cancelled": "Cancelled. Nothing changed.",
  "signin.failed": "Passkey not accepted. Try again with a passkey registered for this site.",
  "signin.recovery": "First visit, or no passkey any more? Run this in an elevated terminal on the hub's computer and open the link it prints:",

  "linkRefused.noUser.title": "This hub has no passkey yet",
  "linkRefused.noUser.text": "A read-only link works only after someone has registered a passkey here. Run this in an elevated terminal on the hub's computer, open the link it prints and register one. Then open the read-only link again:",
  "linkRefused.gone.title": "This sign-in link does not work any more",
  "linkRefused.gone.text": "It was already used, has expired or is not complete. Print a new one in an elevated terminal on the hub's computer:",
  "linkRefused.signIn": "Open the sign-in page",

  "enroll.title": "Register a passkey for this PC",
  "enroll.button": "Register passkey",
  "enroll.hostname": "Hostname",
  "enroll.link": "Link",
  "enroll.valid": "valid {left} more",
  "enroll.done": "Passkey registered",
  "enroll.open": "Open Agents Hub",
  "enroll.gone": "This link is already used or has expired. Print a new one in an elevated terminal on this PC:",
  "enroll.expiredDuring": "This link expired while Windows Hello was open, so nothing was registered. Print a new one in an elevated terminal on this PC:",
  "enroll.failed": "The passkey was not registered. Try again; the link works until it expires.",
  "enroll.checking": "Checking the link...",
} as const;

/** One catalogue file per area; a test fails on a key defined twice. */
export const en = {
  ...base,
  ...shell,
  ...tasksCore,
  ...tasksFrame,
  ...tasksList,
  ...tasksBoard,
  ...tasksCard,
  ...tasksWaiting,
  ...tasksActivity,
  ...uiList,
  ...uiRecord,
  ...uiFrame,
  ...uiAtlas,
  ...settings,
  ...facts,
  ...diagram,
  ...graph,
  ...graphFrame,
  ...graphInspector,
  ...graphPath,
  ...graphAsof,
  ...graphSnippet,
  ...uiAtlasDiagrams,
  ...atlas,
  ...atlasFrame,
  ...atlasMaps,
  ...atlasProject,
  ...atlasTables,
  ...atlasAsof,
  ...agents,
  ...undo,
} as const;

import { commitMutation } from "react-relay";
import type { Disposable, IEnvironment, MutationConfig, MutationParameters } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { store, useStore } from "../state";
import { toast, toasts } from "./toasts";

/** An agent looks at the site through a link the user made. Null in the user's own session. */
export const readOnlySession = store<{ until: Date; ended: boolean } | null>(null);

export function setReadOnly(until: string | null | undefined, now: Date): void {
  const cur = readOnlySession.get();
  if (!until) {
    if (cur) readOnlySession.set(null);
    return;
  }
  const at = new Date(until);
  const ended = now.getTime() >= at.getTime();
  if (!cur || cur.until.getTime() !== at.getTime() || cur.ended !== ended) readOnlySession.set({ until: at, ended });
}

/** One info toast, never a second while the first is on screen. */
export function writeTried(): void {
  const title = t("shell.readOnly.tried");
  if (toasts.get().some((x) => x.title === title)) return;
  toast({ tone: "info", title, text: t("shell.readOnly.nothing") });
}

export function writeRefused(): void {
  toast({ tone: "error", title: t("shell.readOnly.refused"), text: t("shell.readOnly.nothing") });
}

/** `locked` is the reason to show on the control (null when writable); `tried` is what a click on it calls. */
export function useWriteLock(): { locked: string | null; tried: () => void } {
  const s = useStore(readOnlySession);
  return { locked: s ? t("shell.readOnly.lock") : null, tried: writeTried };
}

export class ReadOnlyError extends Error {
  constructor() {
    super(t("shell.readOnly.lock"));
    this.name = "ReadOnlyError";
  }
}

/** The site's only way to send a mutation (readOnly.test.ts fails on a `commitMutation` anywhere else). */
export function commitWrite<T extends MutationParameters>(env: IEnvironment, config: MutationConfig<T>): Disposable {
  if (readOnlySession.get()) {
    writeTried();
    config.onError?.(new ReadOnlyError());
    return { dispose: () => undefined };
  }
  return commitMutation<T>(env, config);
}

/** True when refused. Each screen calls it just before acting: a window-wide lock would also eat keys other
 * screens read for themselves. */
export function refuseWriteKey(e: { preventDefault: () => void }): boolean {
  if (!readOnlySession.get()) return false;
  e.preventDefault();
  writeTried();
  return true;
}

import { graphql, requestSubscription } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import type { DirRow } from "@agentshub/core/facts/directories";
import { t } from "@agentshub/core/i18n/t";
import type { StepUpTarget } from "../../auth/stepUp";
import { store } from "../../state";
import { toast } from "../../shell/toasts";
import { codeIs, commit, reasonOf } from "../../tasks/BulkBar";
import type { switchRunBackMutation } from "./__generated__/switchRunBackMutation.graphql";
import type { switchRunImportMutation } from "./__generated__/switchRunImportMutation.graphql";
import type { switchRunStepsSubscription } from "./__generated__/switchRunStepsSubscription.graphql";
import type { switchRunSwitchMutation } from "./__generated__/switchRunSwitchMutation.graphql";

/** The step-up targets are the server's, sent as they are; null = the action is not offered. */
export interface DirView extends DirRow {
  unknownState?: string;
  key: string;
  path: string;
  orgName: string;
  noProject: boolean;
  cards: number;
  facts: number;
  shownBy: string[];
  firstDifferingCard: string | null;
  importStepUp: StepUpTarget | null;
  switchStepUp: StepUpTarget | null;
  switchBackStepUp: StepUpTarget | null;
}

export type RunMode = "switch" | "back" | "import";

/** `step` is the last the hub published, 0 before the first. */
export interface DirRun {
  mode: RunMode;
  step: number;
  of: number;
  name: string | null;
}

/** The runs live outside the dialog: success closes it and the row shows the steps. */
export const dirRuns = store<Readonly<Record<string, DirRun>>>({});
export const dirsChanged = store(0);

const stepsSubscription = graphql`
  subscription switchRunStepsSubscription($id: ID!) {
    directorySwitch(id: $id) {
      step
      of
      name
      done
      error
    }
  }
`;

const switchMutation = graphql`
  mutation switchRunSwitchMutation($id: ID!, $grant: String!) {
    switchDirectory(id: $id, grant: $grant) {
      id
      state
    }
  }
`;

const backMutation = graphql`
  mutation switchRunBackMutation($id: ID!, $grant: String!) {
    switchBackDirectory(id: $id, grant: $grant) {
      id
      state
    }
  }
`;

const importMutation = graphql`
  mutation switchRunImportMutation($id: ID!, $grant: String!) {
    importDirectory(id: $id, grant: $grant) {
      cards
      facts
      sourceLines
      linesLanded
      directory {
        id
        state
      }
    }
  }
`;

const setRun = (id: string, run: DirRun | null) => {
  const next = { ...dirRuns.get() };
  if (run) next[id] = run;
  else delete next[id];
  dirRuns.set(next);
};

/** The first event is the current step of a running switch, so a late subscriber misses nothing. A done or failed
 * step, or the stream's end, calls `onEnd`. */
export function followSteps(env: IEnvironment, id: string, onStep: (s: { step: number; of: number; name: string }) => void, onEnd: () => void): () => void {
  let ended = false;
  const end = () => {
    if (ended) return;
    ended = true;
    onEnd();
  };
  const sub = requestSubscription<switchRunStepsSubscription>(env, {
    subscription: stepsSubscription,
    variables: { id },
    onNext: (r) => {
      const s = r?.directorySwitch;
      if (!s || ended) return;
      if (s.done || s.error != null) return end();
      onStep({ step: s.step, of: s.of, name: s.name });
    },
    onCompleted: end,
    onError: end,
  });
  return () => {
    ended = true;
    sub.dispose();
  };
}

/** How long an answered switch still waits for its step stream to end (a stream can be lost without one). */
export const stepsGrace = { ms: 5_000 };

/** Runs on the hub's lifetime: a closed tab does not stop it. A switch subscribes to its steps before the mutation
 * goes out. */
export function startRun(env: IEnvironment, dir: DirView, mode: RunMode, grant: string): Promise<void> {
  setRun(dir.id, { mode, step: 0, of: 4, name: null });
  let streamEnded: () => void = () => undefined;
  const streamEnd = new Promise<void>((resolve) => (streamEnded = resolve));
  let grace: ReturnType<typeof setTimeout> | undefined;
  const stop =
    mode === "switch"
      ? followSteps(
          env,
          dir.id,
          (s) => setRun(dir.id, { mode, ...s }),
          () => streamEnded(),
        )
      : () => undefined;
  const vars = { id: dir.id, grant };
  const run: Promise<unknown> =
    mode === "switch"
      ? commit<switchRunSwitchMutation>(env, switchMutation, vars)
      : mode === "back"
        ? commit<switchRunBackMutation>(env, backMutation, vars)
        : commit<switchRunImportMutation>(env, importMutation, vars).then((r) => {
            const x = r.importDirectory;
            toast({ tone: "success", title: t("facts.dirs.toast.imported"), text: t("facts.dirs.toast.importedText", { cards: x.cards, facts: x.facts, landed: x.linesLanded, lines: x.sourceLines }) });
          });
  return run
    .then(
      // The answer comes over HTTP, the steps over the socket: the answer can land first, so the row keeps the steps
      // until the stream ends, at most `stepsGrace.ms`.
      () => (mode === "switch" ? Promise.race([streamEnd, new Promise<void>((resolve) => (grace = setTimeout(resolve, stepsGrace.ms)))]) : undefined),
      (e: unknown) => {
        // Only a REFUSED answer says what happened; anything else is unknown until the `finally` below reads the row
        // again.
        if (!codeIs(e, "REFUSED")) return toast({ tone: "info", title: t("facts.dirs.toast.lost"), text: t("facts.dirs.toast.lostText") });
        const title = mode === "switch" ? "facts.dirs.toast.switchFailed" : mode === "back" ? "facts.dirs.toast.backFailed" : "facts.dirs.toast.importFailed";
        toast({ tone: "error", title: t(title), text: reasonOf(e) });
      },
    )
    .finally(() => {
      clearTimeout(grace);
      stop();
      setRun(dir.id, null);
      dirsChanged.set(dirsChanged.get() + 1);
    });
}

export function targetOf(dir: DirView, mode: RunMode): StepUpTarget | null {
  if (dir.unknownState !== undefined) return null;
  if (mode === "import") return dir.state === "NOT_IMPORTED" ? dir.importStepUp : null;
  if (mode === "switch") return dir.state === "SHADOW" ? dir.switchStepUp : null;
  return dir.state === "SWITCHED" ? dir.switchBackStepUp : null;
}

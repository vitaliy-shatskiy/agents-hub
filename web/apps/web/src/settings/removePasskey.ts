import type { PasskeysApi, RemovedPasskey } from "./passkeysApi";
import { stateOf, stepUp, type StepState } from "../auth/stepUp";

/** A cancel before the mutation goes out removes nothing, even when the grant has already come back (D118). */
export async function removePasskey(p: { id: string; credentialId: string }, onState: (s: StepState) => void, deps: { remove: PasskeysApi["remove"]; signal: AbortSignal }): Promise<RemovedPasskey | null> {
  onState("waiting");
  try {
    const grant = await stepUp({ action: "remove-passkey", subject: p.credentialId }, deps.signal);
    if (deps.signal.aborted) {
      onState("cancelled");
      return null;
    }
    const removed = await deps.remove(p.id, grant);
    onState("done");
    return removed;
  } catch (e) {
    onState(stateOf(e));
    return null;
  }
}

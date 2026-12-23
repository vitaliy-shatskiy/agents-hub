// A fresh passkey assertion for one action on one subject (D112, D118, D129). The hub binds the ceremony to them and
// answers a single-use grant valid two minutes (D185).
import { ask, CeremonyError, post } from "./passkey";
import { unauthorized } from "../state";

export type StepState = "idle" | "waiting" | "cancelled" | "refused" | "done" | "failed";

/** Passkey management builds its own target; the others come from the server and are sent as they are, so the web
 * holds no action string or directory key of its own. */
export interface StepUpTarget {
  action: string;
  subject: string;
}

/** A cancel in Windows Hello throws `cancelled`, a passkey the hub rejects `refused`, no answer `unreachable`. */
export async function stepUp(target: StepUpTarget, signal: AbortSignal): Promise<string> {
  const { action, subject } = target;
  const options = await post("/auth/stepup/options", { action, subject });
  if (options.status === 401) unauthorized();
  if (!options.ok) throw new CeremonyError("unreachable");
  const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON((await options.json()) as PublicKeyCredentialRequestOptionsJSON);
  const credential = await ask(() => navigator.credentials.get({ publicKey, signal }));
  if (signal.aborted) throw new CeremonyError("cancelled");
  const done = await post("/auth/stepup/complete", { action, subject, credential: credential.toJSON() });
  if (!done.ok) throw new CeremonyError("refused");
  // Cancelled while the hub was answering: the grant is dropped.
  if (signal.aborted) throw new CeremonyError("cancelled");
  return ((await done.json()) as { grant: string }).grant;
}

export function stateOf(e: unknown): "cancelled" | "refused" | "failed" {
  if (e instanceof CeremonyError) return e.outcome === "cancelled" ? "cancelled" : e.outcome === "refused" ? "refused" : "failed";
  return "failed";
}

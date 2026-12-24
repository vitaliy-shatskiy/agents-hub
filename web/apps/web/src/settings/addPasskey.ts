// Two presses, because the browser opens the creation prompt only on a user gesture (D129, D185).
import { ask, CeremonyError, post } from "../auth/passkey";
import { unauthorized } from "../state";
import { stepUp } from "../auth/stepUp";

/** Valid once, for two minutes from issue (`StepUpGrants.Lifetime`, D185). */
export const grantLifetimeMs = 2 * 60_000;

export interface AddGrant {
  grant: string;
  issuedAt: number;
}

export const grantExpired = (g: AddGrant | null, now: number) => g === null || now - g.issuedAt >= grantLifetimeMs;

/** A cancel while `/auth/stepup/complete` is in flight drops the grant. */
export async function confirmAdd(signal: AbortSignal): Promise<AddGrant> {
  const grant = await stepUp({ action: "add-passkey", subject: "new" }, signal);
  if (signal.aborted) throw new CeremonyError("cancelled");
  return { grant, issuedAt: Date.now() };
}

/** Step 2 spends the grant. No other passkey ceremony may start until it settles (Identity keeps one per browser). */
export async function createPasskey(grant: string, signal: AbortSignal): Promise<boolean> {
  const options = await post("/auth/passkeys/options", { grant });
  if (options.status === 401) unauthorized();
  if (options.status === 403) throw new CeremonyError("expired");
  if (!options.ok) throw new CeremonyError("unreachable");
  const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON((await options.json()) as PublicKeyCredentialCreationOptionsJSON);
  const credential = await ask(() => navigator.credentials.create({ publicKey, signal }));
  if (signal.aborted) throw new CeremonyError("cancelled");
  const done = await post("/auth/passkeys/complete", { credential: credential.toJSON() });
  if (!done.ok) throw new CeremonyError("refused");
  return true;
}

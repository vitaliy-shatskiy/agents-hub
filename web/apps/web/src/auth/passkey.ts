// Passkey ceremonies against the hub's /auth endpoints (D106, D110, D122).

/** `gone`: the link was used or had expired before Windows Hello asked; `expired`: it expired while open (D123). */
export type Outcome = "cancelled" | "refused" | "gone" | "expired" | "unreachable";

export class CeremonyError extends Error {
  constructor(readonly outcome: Outcome) {
    super(`passkey: ${outcome}`);
  }
}

export async function post(path: string, body: unknown): Promise<Response> {
  try {
    return await fetch(path, {
      method: "POST",
      credentials: "same-origin",
      headers: { "Content-Type": "application/json", "X-AgentsHub-Site": "1" },
      body: JSON.stringify(body),
    });
  } catch {
    throw new CeremonyError("unreachable");
  }
}

/** A cancel, an abort or no matching passkey is a cancel, never an error. */
export async function ask(run: () => Promise<Credential | null>): Promise<PublicKeyCredential> {
  try {
    const c = await run();
    if (c) return c as PublicKeyCredential;
  } catch (e) {
    if (!(e instanceof DOMException) || (e.name !== "NotAllowedError" && e.name !== "AbortError")) throw new CeremonyError("refused");
  }
  throw new CeremonyError("cancelled");
}

/** Returns the internal path the hub says to go to. */
export async function signIn(returnUrl: string | null, signal: AbortSignal): Promise<string> {
  const options = await post("/auth/signin/options", {});
  if (!options.ok) throw new CeremonyError("refused");
  const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON((await options.json()) as PublicKeyCredentialRequestOptionsJSON);
  const credential = await ask(() => navigator.credentials.get({ publicKey, signal }));
  const done = await post("/auth/signin/complete", { credential: credential.toJSON(), returnUrl });
  if (!done.ok) throw new CeremonyError("refused");
  return ((await done.json()) as { returnTo: string }).returnTo;
}

export interface EnrollLink {
  expiresAt: Date;
  host: string;
}

/** Null when the link is used, expired or not a link. */
export async function enrollLink(token: string): Promise<EnrollLink | null> {
  if (token === "") return null;
  const res = await post("/auth/enroll/options", { token });
  if (!res.ok) return null;
  const options = (await res.json()) as { linkExpiresAt?: string; rp?: { id?: string } };
  if (!options.linkExpiresAt) return null;
  return { expiresAt: new Date(options.linkExpiresAt), host: options.rp?.id ?? window.location.hostname };
}

export async function enroll(token: string, signal: AbortSignal): Promise<void> {
  const options = await post("/auth/enroll/options", { token });
  if (options.status === 403) throw new CeremonyError("gone");
  if (!options.ok) throw new CeremonyError("refused");
  const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON((await options.json()) as PublicKeyCredentialCreationOptionsJSON);
  const credential = await ask(() => navigator.credentials.create({ publicKey, signal }));
  const done = await post("/auth/enroll/complete", { token, credential: credential.toJSON() });
  // 410: the link went while Windows Hello was open (D123).
  if (done.status === 410) throw new CeremonyError("expired");
  if (!done.ok) throw new CeremonyError("refused");
}

export async function signOut(): Promise<void> {
  await post("/auth/signout", {});
}

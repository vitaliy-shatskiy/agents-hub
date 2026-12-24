/**
 * The per-field rule a site write applies after `CONFLICT` and a refetch (D104): a queued Save with no `conflict` field
 * is resent without asking.
 */
export type FieldOutcome = "resend" | "nothing" | "conflict";

/** `base` = the value the editor opened on, `mine` = the edit, `theirs` = stored now. Null is a value. */
export function fieldConflict(base: string | null, mine: string | null, theirs: string | null): FieldOutcome {
  if (mine === base || mine === theirs) return "nothing";
  if (theirs === base) return "resend";
  return "conflict";
}

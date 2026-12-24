// The site's persisted GraphQL operations, for specs that hold or watch one request.
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

const ops = JSON.parse(readFileSync(resolve(import.meta.dirname, "../persisted-operations.json"), "utf8")) as Record<string, string>;

/** The persisted id of an operation, named by the start of its text (`query TaskListQuery`). */
export const persistedId = (op: string) => {
  const found = Object.entries(ops).find(([, text]) => text.startsWith(`${op}(`));
  if (!found) throw new Error(`no persisted operation ${op}`);
  return found[0];
};

/** The persisted id a /graphql POST carries; undefined for anything else. */
export const opId = (req: { method: () => string; postDataJSON: () => unknown }) => (req.method() === "POST" ? (req.postDataJSON() as { id?: string } | null)?.id : undefined);

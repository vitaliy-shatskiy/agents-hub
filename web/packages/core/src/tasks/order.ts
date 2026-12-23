import type { Priority } from "./vocab";
import type { TaskOrder } from "./filter";

/** What a row needs to find its place in any order (the server's `TaskKey`). */
export interface Sortable {
  projectKey: string;
  number: number;
  priority: Priority;
  updatedAt: string;
  createdAt: string;
  rowId: number;
}

const ordinal = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);
const num = (a: number, b: number) => a - b;
/** An instant; an unreadable time sorts as the oldest. */
const time = (s: string) => {
  const ms = Date.parse(s);
  return Number.isNaN(ms) ? -Infinity : ms;
};
const instant = (a: string, b: string) => {
  const x = time(a);
  const y = time(b);
  return x < y ? -1 : x > y ? 1 : 0;
};

/** The server's orders (`UbtService.Query.cs`), each ending in the row id so rows never tie. */
export function compareTasks(order: TaskOrder): (a: Sortable, b: Sortable) => number {
  switch (order) {
    case "number":
      return (a, b) => ordinal(a.projectKey, b.projectKey) || num(a.number, b.number) || num(a.rowId, b.rowId);
    case "updated":
      return (a, b) => instant(b.updatedAt, a.updatedAt) || num(b.rowId, a.rowId);
    case "priority":
      return (a, b) => ordinal(a.priority, b.priority) || instant(b.updatedAt, a.updatedAt) || num(b.rowId, a.rowId);
    case "newest":
      return (a, b) => instant(b.createdAt, a.createdAt) || num(b.rowId, a.rowId);
  }
}

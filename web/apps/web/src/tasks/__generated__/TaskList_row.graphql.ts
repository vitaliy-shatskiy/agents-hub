/**
 * @generated SignedSource<<9cd8214fc2693e6381d0afa195b5d5aa>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderInlineDataFragment } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
import { FragmentRefs } from "relay-runtime";
export type TaskList_row$data = {
  readonly blockedReason: ReadonlyArray<string>;
  readonly createdAt: string;
  readonly deferUntil: string | null | undefined;
  readonly displayId: string;
  readonly dueAt: string | null | undefined;
  readonly hours: number | null | undefined;
  readonly id: string;
  readonly isBlocked: boolean;
  readonly labels: ReadonlyArray<string>;
  readonly priority: Priority;
  readonly project: {
    readonly colourSlot: number | null | undefined;
    readonly confirmed: boolean;
    readonly id: string;
    readonly key: string;
    readonly name: string;
    readonly work: boolean;
  };
  readonly revision: number;
  readonly rowId: number;
  readonly size: TaskSize | null | undefined;
  readonly stats: {
    readonly lastChange: {
      readonly agent: string | null | undefined;
      readonly at: string;
      readonly session: string | null | undefined;
    };
  };
  readonly status: TaskStatus;
  readonly storedStatus: TaskStatus;
  readonly title: string;
  readonly type: string;
  readonly updatedAt: string;
  readonly work: boolean;
  readonly " $fragmentType": "TaskList_row";
};
export type TaskList_row$key = {
  readonly " $data"?: TaskList_row$data;
  readonly " $fragmentSpreads": FragmentRefs<"TaskList_row">;
};

const node: ReaderInlineDataFragment = {
  "kind": "InlineDataFragment",
  "name": "TaskList_row"
};

(node as any).hash = "a4e004b608c31b0fd9f7c4fa9fe34325";

export default node;

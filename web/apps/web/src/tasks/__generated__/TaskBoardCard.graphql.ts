/**
 * @generated SignedSource<<5060b74a899bc177045d67b74a284b4f>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderInlineDataFragment } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
import { FragmentRefs } from "relay-runtime";
export type TaskBoardCard$data = {
  readonly blockedReason: ReadonlyArray<string>;
  readonly createdAt: string;
  readonly displayId: string;
  readonly id: string;
  readonly isBlocked: boolean;
  readonly priority: Priority;
  readonly project: {
    readonly colourSlot: number | null | undefined;
    readonly confirmed: boolean;
    readonly key: string;
  };
  readonly revision: number;
  readonly rowId: number;
  readonly status: TaskStatus;
  readonly storedStatus: TaskStatus;
  readonly title: string;
  readonly updatedAt: string;
  readonly waitingForOwner: boolean;
  readonly work: boolean;
  readonly " $fragmentType": "TaskBoardCard";
};
export type TaskBoardCard$key = {
  readonly " $data"?: TaskBoardCard$data;
  readonly " $fragmentSpreads": FragmentRefs<"TaskBoardCard">;
};

const node: ReaderInlineDataFragment = {
  "kind": "InlineDataFragment",
  "name": "TaskBoardCard"
};

(node as any).hash = "a603fa4b64500c74f84eb8e47ff25d61";

export default node;

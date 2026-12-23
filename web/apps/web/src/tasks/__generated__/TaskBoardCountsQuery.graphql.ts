/**
 * @generated SignedSource<<25a5f0b8b9713be912e7b3ad70b13e41>>
 * @relayHash 32c1743474041b67c62fcfbca3dfd892
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID c2d37589e3189f4648b5b7015a8516e82c826f2d6f3516114f8ad5fd6841c879

import { ConcreteRequest } from 'relay-runtime';
export type AuthorKind = "AGENT" | "OWNER" | "%future added value";
export type OrgScope = "ALL" | "PERSONAL" | "WORK" | "%future added value";
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type TaskFilterInput = {
  blockedOnly?: boolean;
  changedBy?: AuthorKind | null | undefined;
  changedBySession?: string | null | undefined;
  changedSince?: string | null | undefined;
  labels?: ReadonlyArray<string> | null | undefined;
  org?: OrgScope;
  priorities?: ReadonlyArray<Priority> | null | undefined;
  projects?: ReadonlyArray<string> | null | undefined;
  readyOnly?: boolean;
  sizes?: ReadonlyArray<TaskSize> | null | undefined;
  statuses?: ReadonlyArray<TaskStatus> | null | undefined;
  text?: string | null | undefined;
  types?: ReadonlyArray<string> | null | undefined;
};
export type TaskBoardCountsQuery$variables = {
  filter: TaskFilterInput;
};
export type TaskBoardCountsQuery$data = {
  readonly taskCounts: {
    readonly byBoardColumn: ReadonlyArray<{
      readonly count: number;
      readonly status: TaskStatus;
    }>;
  };
};
export type TaskBoardCountsQuery = {
  response: TaskBoardCountsQuery$data;
  variables: TaskBoardCountsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "filter"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "filter",
        "variableName": "filter"
      }
    ],
    "concreteType": "TaskCounts",
    "kind": "LinkedField",
    "name": "taskCounts",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "StatusCount",
        "kind": "LinkedField",
        "name": "byBoardColumn",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "status",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "count",
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ],
    "storageKey": null
  }
];
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "TaskBoardCountsQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "TaskBoardCountsQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "32c1743474041b67c62fcfbca3dfd892",
    "id": "c2d37589e3189f4648b5b7015a8516e82c826f2d6f3516114f8ad5fd6841c879",
    "metadata": {},
    "name": "TaskBoardCountsQuery",
    "operationKind": "query",
    "text": "query TaskBoardCountsQuery(\n  $filter: TaskFilterInput!\n) {\n  taskCounts(filter: $filter) {\n    byBoardColumn {\n      status\n      count\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "c02791a1a6cec49b81ffe72135de3218";

export default node;

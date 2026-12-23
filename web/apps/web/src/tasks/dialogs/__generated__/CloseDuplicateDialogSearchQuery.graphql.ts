/**
 * @generated SignedSource<<da708d174b063ca7323c2662be7014d8>>
 * @relayHash 75e5740cc547b4aa825e30394366cbd6
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 34c281301115386ea367418203c94bf717fc092c468941b96976b04cb848fec7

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
export type CloseDuplicateDialogSearchQuery$variables = {
  filter: TaskFilterInput;
};
export type CloseDuplicateDialogSearchQuery$data = {
  readonly tasks: {
    readonly edges: ReadonlyArray<{
      readonly node: {
        readonly displayId: string;
        readonly id: string;
        readonly title: string;
      };
    }>;
  };
};
export type CloseDuplicateDialogSearchQuery = {
  response: CloseDuplicateDialogSearchQuery$data;
  variables: CloseDuplicateDialogSearchQuery$variables;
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
      },
      {
        "kind": "Literal",
        "name": "first",
        "value": 20
      }
    ],
    "concreteType": "TaskConnection",
    "kind": "LinkedField",
    "name": "tasks",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "TaskEdge",
        "kind": "LinkedField",
        "name": "edges",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "Task",
            "kind": "LinkedField",
            "name": "node",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "id",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "displayId",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "title",
                "storageKey": null
              }
            ],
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
    "name": "CloseDuplicateDialogSearchQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "CloseDuplicateDialogSearchQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "75e5740cc547b4aa825e30394366cbd6",
    "id": "34c281301115386ea367418203c94bf717fc092c468941b96976b04cb848fec7",
    "metadata": {},
    "name": "CloseDuplicateDialogSearchQuery",
    "operationKind": "query",
    "text": "query CloseDuplicateDialogSearchQuery(\n  $filter: TaskFilterInput!\n) {\n  tasks(filter: $filter, first: 20) {\n    edges {\n      node {\n        id\n        displayId\n        title\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "e7c79bc7369baf83cc7b2246f1ef3b83";

export default node;

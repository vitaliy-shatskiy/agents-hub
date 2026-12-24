/**
 * @generated SignedSource<<95c013052fe9a3a1db70a8ee6d957daf>>
 * @relayHash f46dd4ca45fb0a6ae64c7526e0ddaef1
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 32b588be532ddc256cc660fd569830cb0ea0076d46076a6bcdeded87aa43356d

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
export type paletteTasksQuery$variables = {
  filter: TaskFilterInput;
  first: number;
};
export type paletteTasksQuery$data = {
  readonly tasks: {
    readonly edges: ReadonlyArray<{
      readonly node: {
        readonly displayId: string;
        readonly title: string;
      };
    }>;
  };
};
export type paletteTasksQuery = {
  response: paletteTasksQuery$data;
  variables: paletteTasksQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "filter"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "first"
  }
],
v1 = [
  {
    "kind": "Variable",
    "name": "filter",
    "variableName": "filter"
  },
  {
    "kind": "Variable",
    "name": "first",
    "variableName": "first"
  }
],
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "displayId",
  "storageKey": null
},
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "title",
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "paletteTasksQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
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
                  (v2/*:: as any*/),
                  (v3/*:: as any*/)
                ],
                "storageKey": null
              }
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ],
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "paletteTasksQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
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
                  (v2/*:: as any*/),
                  (v3/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "kind": "ScalarField",
                    "name": "id",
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
    ]
  },
  "params": {
    "cacheID": "f46dd4ca45fb0a6ae64c7526e0ddaef1",
    "id": "32b588be532ddc256cc660fd569830cb0ea0076d46076a6bcdeded87aa43356d",
    "metadata": {},
    "name": "paletteTasksQuery",
    "operationKind": "query",
    "text": "query paletteTasksQuery(\n  $filter: TaskFilterInput!\n  $first: Int!\n) {\n  tasks(filter: $filter, first: $first) {\n    edges {\n      node {\n        displayId\n        title\n        id\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "d93b5f793d68e7cc6d0df7e96423dcd2";

export default node;

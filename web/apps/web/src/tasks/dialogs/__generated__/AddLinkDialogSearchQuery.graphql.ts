/**
 * @generated SignedSource<<9e262d6a28ca003da560200082ff3de9>>
 * @relayHash 445a61a554c6d9066b939f0358a48495
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID a084ecd6eeff5024e27a95f87d6aeaed7652f6c04bd310abe47ecbdaaea668d1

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
export type AddLinkDialogSearchQuery$variables = {
  filter: TaskFilterInput;
};
export type AddLinkDialogSearchQuery$data = {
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
export type AddLinkDialogSearchQuery = {
  response: AddLinkDialogSearchQuery$data;
  variables: AddLinkDialogSearchQuery$variables;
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
    "name": "AddLinkDialogSearchQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "AddLinkDialogSearchQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "445a61a554c6d9066b939f0358a48495",
    "id": "a084ecd6eeff5024e27a95f87d6aeaed7652f6c04bd310abe47ecbdaaea668d1",
    "metadata": {},
    "name": "AddLinkDialogSearchQuery",
    "operationKind": "query",
    "text": "query AddLinkDialogSearchQuery(\n  $filter: TaskFilterInput!\n) {\n  tasks(filter: $filter, first: 20) {\n    edges {\n      node {\n        id\n        displayId\n        title\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "c97ca7539d1be87b054744ebf9f012b7";

export default node;

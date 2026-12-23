/**
 * @generated SignedSource<<c762556499fe58c6fe7348932a748bf5>>
 * @relayHash fa0a98468af1ee46f2926dde2e91be23
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID a4401fae9d6ac1d9510aae0d6e2a6cd4d097cf164467c54508fddcb1e9943c8f

import { ConcreteRequest } from 'relay-runtime';
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type AnswerDialogTaskQuery$variables = {
  id: string;
};
export type AnswerDialogTaskQuery$data = {
  readonly node: {
    readonly id?: string;
    readonly labels?: ReadonlyArray<string>;
    readonly revision?: number;
    readonly stats?: {
      readonly lastChange: {
        readonly agent: string | null | undefined;
        readonly at: string;
        readonly session: string | null | undefined;
      };
    };
    readonly status?: TaskStatus;
    readonly title?: string;
    readonly waitingForOwner?: boolean;
  } | null | undefined;
};
export type AnswerDialogTaskQuery = {
  response: AnswerDialogTaskQuery$data;
  variables: AnswerDialogTaskQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "id"
  }
],
v1 = [
  {
    "kind": "Variable",
    "name": "id",
    "variableName": "id"
  }
],
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "title",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "status",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "labels",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "waitingForOwner",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "revision",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "concreteType": "TaskStats",
  "kind": "LinkedField",
  "name": "stats",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "concreteType": "Provenance",
      "kind": "LinkedField",
      "name": "lastChange",
      "plural": false,
      "selections": [
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "at",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "agent",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "session",
          "storageKey": null
        }
      ],
      "storageKey": null
    }
  ],
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "AnswerDialogTaskQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": null,
        "kind": "LinkedField",
        "name": "node",
        "plural": false,
        "selections": [
          {
            "kind": "InlineFragment",
            "selections": [
              (v2/*:: as any*/),
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/)
            ],
            "type": "Task",
            "abstractKey": null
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
    "name": "AnswerDialogTaskQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": null,
        "kind": "LinkedField",
        "name": "node",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "__typename",
            "storageKey": null
          },
          (v2/*:: as any*/),
          {
            "kind": "InlineFragment",
            "selections": [
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/)
            ],
            "type": "Task",
            "abstractKey": null
          }
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "fa0a98468af1ee46f2926dde2e91be23",
    "id": "a4401fae9d6ac1d9510aae0d6e2a6cd4d097cf164467c54508fddcb1e9943c8f",
    "metadata": {},
    "name": "AnswerDialogTaskQuery",
    "operationKind": "query",
    "text": "query AnswerDialogTaskQuery(\n  $id: ID!\n) {\n  node(id: $id) {\n    __typename\n    ... on Task {\n      id\n      title\n      status\n      labels\n      waitingForOwner\n      revision\n      stats {\n        lastChange {\n          at\n          agent\n          session\n        }\n      }\n    }\n    id\n  }\n}\n"
  }
};
})();

(node as any).hash = "c17a763c8b7ba9c94e16e31a2a1824b5";

export default node;

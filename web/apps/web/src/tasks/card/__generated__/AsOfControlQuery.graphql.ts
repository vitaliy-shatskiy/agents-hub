/**
 * @generated SignedSource<<15b8e1e0ed3e3e9c59266fb17772c0e2>>
 * @relayHash 32e93f819fb2e6e95ad5b9419508e9cc
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 419a79db0eb93f93e1d38cff9c5d0c08d03dd0add7770ef23febf8c16b7130c1

import { ConcreteRequest } from 'relay-runtime';
export type AsOfControlQuery$variables = {
  code: string;
};
export type AsOfControlQuery$data = {
  readonly task: {
    readonly createdAt: string;
    readonly history: {
      readonly edges: ReadonlyArray<{
        readonly node: {
          readonly by: {
            readonly agent: string | null | undefined;
            readonly at: string;
          };
          readonly kind: string;
          readonly seq: number;
        };
      }>;
      readonly totalCount: number;
    };
    readonly rowId: number;
  } | null | undefined;
};
export type AsOfControlQuery = {
  response: AsOfControlQuery$data;
  variables: AsOfControlQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "code"
  }
],
v1 = [
  {
    "kind": "Variable",
    "name": "displayId",
    "variableName": "code"
  }
],
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "createdAt",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": [
    {
      "kind": "Literal",
      "name": "first",
      "value": 100
    }
  ],
  "concreteType": "HistoryConnection",
  "kind": "LinkedField",
  "name": "history",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "totalCount",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "concreteType": "HistoryEdge",
      "kind": "LinkedField",
      "name": "edges",
      "plural": true,
      "selections": [
        {
          "alias": null,
          "args": null,
          "concreteType": "HistoryEntry",
          "kind": "LinkedField",
          "name": "node",
          "plural": false,
          "selections": [
            {
              "alias": null,
              "args": null,
              "kind": "ScalarField",
              "name": "seq",
              "storageKey": null
            },
            {
              "alias": null,
              "args": null,
              "kind": "ScalarField",
              "name": "kind",
              "storageKey": null
            },
            {
              "alias": null,
              "args": null,
              "concreteType": "Provenance",
              "kind": "LinkedField",
              "name": "by",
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
  ],
  "storageKey": "history(first:100)"
};
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "AsOfControlQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "task",
        "plural": false,
        "selections": [
          (v2/*:: as any*/),
          (v3/*:: as any*/),
          (v4/*:: as any*/)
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
    "name": "AsOfControlQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "task",
        "plural": false,
        "selections": [
          (v2/*:: as any*/),
          (v3/*:: as any*/),
          (v4/*:: as any*/),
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
    ]
  },
  "params": {
    "cacheID": "32e93f819fb2e6e95ad5b9419508e9cc",
    "id": "419a79db0eb93f93e1d38cff9c5d0c08d03dd0add7770ef23febf8c16b7130c1",
    "metadata": {},
    "name": "AsOfControlQuery",
    "operationKind": "query",
    "text": "query AsOfControlQuery(\n  $code: String!\n) {\n  task(displayId: $code) {\n    rowId\n    createdAt\n    history(first: 100) {\n      totalCount\n      edges {\n        node {\n          seq\n          kind\n          by {\n            at\n            agent\n          }\n        }\n      }\n    }\n    id\n  }\n}\n"
  }
};
})();

(node as any).hash = "e5f25d932d6df5e978919b929250551e";

export default node;

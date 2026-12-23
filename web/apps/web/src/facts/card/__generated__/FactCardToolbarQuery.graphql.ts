/**
 * @generated SignedSource<<cdf8e4d00c0b4f9e4c74fcc3985b93ba>>
 * @relayHash e6e84e1b710012750e1869b3b5f6e5a8
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 31a294ce813b9c37a8ef08b821e6f96451edcac646c8a2c422092ebf35b5039f

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type FactCardToolbarQuery$variables = {
  displayId: string;
  scope: FactScopeInput;
};
export type FactCardToolbarQuery$data = {
  readonly fact: {
    readonly history: {
      readonly edges: ReadonlyArray<{
        readonly node: {
          readonly by: {
            readonly agent: string | null | undefined;
            readonly at: string;
          };
          readonly seq: number;
        };
      }>;
      readonly totalCount: number;
    };
    readonly id: string;
    readonly rowId: number;
    readonly validFrom: string;
  } | null | undefined;
};
export type FactCardToolbarQuery = {
  response: FactCardToolbarQuery$data;
  variables: FactCardToolbarQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "displayId"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "scope"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "displayId",
        "variableName": "displayId"
      },
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "Fact",
    "kind": "LinkedField",
    "name": "fact",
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
        "name": "rowId",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "validFrom",
        "storageKey": null
      },
      {
        "alias": null,
        "args": [
          {
            "kind": "Literal",
            "name": "first",
            "value": 20
          }
        ],
        "concreteType": "FactHistoryConnection",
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
            "concreteType": "FactHistoryEdge",
            "kind": "LinkedField",
            "name": "edges",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "FactHistoryEntry",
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
        "storageKey": "history(first:20)"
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
    "name": "FactCardToolbarQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "FactCardToolbarQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "e6e84e1b710012750e1869b3b5f6e5a8",
    "id": "31a294ce813b9c37a8ef08b821e6f96451edcac646c8a2c422092ebf35b5039f",
    "metadata": {},
    "name": "FactCardToolbarQuery",
    "operationKind": "query",
    "text": "query FactCardToolbarQuery(\n  $displayId: String!\n  $scope: FactScopeInput!\n) {\n  fact(displayId: $displayId, scope: $scope) {\n    id\n    rowId\n    validFrom\n    history(first: 20) {\n      totalCount\n      edges {\n        node {\n          seq\n          by {\n            at\n            agent\n          }\n        }\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "661f9f390ad28f79d4d237a2f3f7fba7";

export default node;

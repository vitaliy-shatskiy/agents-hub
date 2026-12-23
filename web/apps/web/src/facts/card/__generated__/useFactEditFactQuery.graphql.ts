/**
 * @generated SignedSource<<9df72b579145b4c7d0eaf17f37bc5a76>>
 * @relayHash 82a4609504c2c7109da332b18c3265b2
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 215d1d882e79eb0a2c15882f83544be1836cbcebbd2a1bd15230b0df7f4d8330

import { ConcreteRequest } from 'relay-runtime';
import { FragmentRefs } from "relay-runtime";
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useFactEditFactQuery$variables = {
  displayId: string;
  scope: FactScopeInput;
};
export type useFactEditFactQuery$data = {
  readonly fact: {
    readonly chain: {
      readonly newer: ReadonlyArray<{
        readonly displayId: string;
        readonly id: string;
        readonly text: string;
        readonly validTo: string | null | undefined;
      }>;
    };
    readonly howToApply: string | null | undefined;
    readonly id: string;
    readonly lastChange: {
      readonly edges: ReadonlyArray<{
        readonly node: {
          readonly by: {
            readonly account: string | null | undefined;
            readonly agent: string | null | undefined;
            readonly at: string;
            readonly model: string | null | undefined;
            readonly session: string | null | undefined;
          };
        };
      }>;
    };
    readonly revision: number;
    readonly text: string;
    readonly validTo: string | null | undefined;
    readonly why: string | null | undefined;
    readonly " $fragmentSpreads": FragmentRefs<"FactCard_fact">;
  } | null | undefined;
};
export type useFactEditFactQuery = {
  response: useFactEditFactQuery$data;
  variables: useFactEditFactQuery$variables;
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
  "name": "revision",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "text",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "why",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "howToApply",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "validTo",
  "storageKey": null
},
v8 = [
  {
    "kind": "Literal",
    "name": "cap",
    "value": 20
  }
],
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "displayId",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "concreteType": "Fact",
  "kind": "LinkedField",
  "name": "newer",
  "plural": true,
  "selections": [
    (v2/*:: as any*/),
    (v9/*:: as any*/),
    (v4/*:: as any*/),
    (v7/*:: as any*/)
  ],
  "storageKey": null
},
v11 = [
  {
    "kind": "Literal",
    "name": "first",
    "value": 1
  }
],
v12 = {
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
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "session",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "account",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "model",
      "storageKey": null
    }
  ],
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v14 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v15 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v16 = [
  (v2/*:: as any*/),
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "slug",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "realPath",
    "storageKey": null
  }
];
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "useFactEditFactQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "Fact",
        "kind": "LinkedField",
        "name": "fact",
        "plural": false,
        "selections": [
          (v2/*:: as any*/),
          (v3/*:: as any*/),
          (v4/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          {
            "alias": null,
            "args": (v8/*:: as any*/),
            "concreteType": "FactChain",
            "kind": "LinkedField",
            "name": "chain",
            "plural": false,
            "selections": [
              (v10/*:: as any*/)
            ],
            "storageKey": "chain(cap:20)"
          },
          {
            "alias": "lastChange",
            "args": (v11/*:: as any*/),
            "concreteType": "FactHistoryConnection",
            "kind": "LinkedField",
            "name": "history",
            "plural": false,
            "selections": [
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
                      (v12/*:: as any*/)
                    ],
                    "storageKey": null
                  }
                ],
                "storageKey": null
              }
            ],
            "storageKey": "history(first:1)"
          },
          {
            "args": null,
            "kind": "FragmentSpread",
            "name": "FactCard_fact"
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
    "name": "useFactEditFactQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "Fact",
        "kind": "LinkedField",
        "name": "fact",
        "plural": false,
        "selections": [
          (v2/*:: as any*/),
          (v3/*:: as any*/),
          (v4/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          {
            "alias": null,
            "args": (v8/*:: as any*/),
            "concreteType": "FactChain",
            "kind": "LinkedField",
            "name": "chain",
            "plural": false,
            "selections": [
              (v10/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Fact",
                "kind": "LinkedField",
                "name": "older",
                "plural": true,
                "selections": [
                  (v2/*:: as any*/),
                  (v9/*:: as any*/),
                  (v4/*:: as any*/)
                ],
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "capped",
                "storageKey": null
              }
            ],
            "storageKey": "chain(cap:20)"
          },
          {
            "alias": "lastChange",
            "args": (v11/*:: as any*/),
            "concreteType": "FactHistoryConnection",
            "kind": "LinkedField",
            "name": "history",
            "plural": false,
            "selections": [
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
                      (v12/*:: as any*/),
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
                        "name": "op",
                        "storageKey": null
                      },
                      {
                        "alias": null,
                        "args": null,
                        "concreteType": "FieldDiff",
                        "kind": "LinkedField",
                        "name": "changes",
                        "plural": true,
                        "selections": [
                          {
                            "alias": null,
                            "args": null,
                            "kind": "ScalarField",
                            "name": "field",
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
            "storageKey": "history(first:1)"
          },
          (v13/*:: as any*/),
          (v9/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "type",
            "storageKey": null
          },
          (v14/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "orgName",
            "storageKey": null
          },
          (v15/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "Project",
            "kind": "LinkedField",
            "name": "project",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "key",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "name",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "colourSlot",
                "storageKey": null
              },
              (v15/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "confirmed",
                "storageKey": null
              },
              (v2/*:: as any*/)
            ],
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
            "args": null,
            "kind": "ScalarField",
            "name": "verifiedAt",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "freshness",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "staleReasons",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "needsCheck",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "checkId",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "owner",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "fileOwnedPath",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "retireReason",
            "storageKey": null
          },
          {
            "alias": null,
            "args": [
              {
                "kind": "Literal",
                "name": "first",
                "value": 50
              }
            ],
            "concreteType": "MemoryCard",
            "kind": "LinkedField",
            "name": "cards",
            "plural": true,
            "selections": (v16/*:: as any*/),
            "storageKey": "cards(first:50)"
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "cardCount",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "FactConflict",
            "kind": "LinkedField",
            "name": "conflict",
            "plural": false,
            "selections": [
              (v2/*:: as any*/),
              (v13/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "hubText",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "fileText",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "notice",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "detectedAt",
                "storageKey": null
              },
              (v3/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "choices",
                "storageKey": null
              },
              (v14/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "MemoryCard",
                "kind": "LinkedField",
                "name": "card",
                "plural": false,
                "selections": (v16/*:: as any*/),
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
    "cacheID": "82a4609504c2c7109da332b18c3265b2",
    "id": "215d1d882e79eb0a2c15882f83544be1836cbcebbd2a1bd15230b0df7f4d8330",
    "metadata": {},
    "name": "useFactEditFactQuery",
    "operationKind": "query",
    "text": "query useFactEditFactQuery(\n  $displayId: String!\n  $scope: FactScopeInput!\n) {\n  fact(displayId: $displayId, scope: $scope) {\n    id\n    revision\n    text\n    why\n    howToApply\n    validTo\n    chain(cap: 20) {\n      newer {\n        id\n        displayId\n        text\n        validTo\n      }\n    }\n    lastChange: history(first: 1) {\n      edges {\n        node {\n          by {\n            at\n            agent\n            session\n            account\n            model\n          }\n        }\n      }\n    }\n    ...FactCard_fact\n  }\n}\n\nfragment FactCard_fact on Fact {\n  id\n  rowId\n  displayId\n  type\n  kind\n  text\n  why\n  howToApply\n  orgName\n  work\n  project {\n    key\n    name\n    colourSlot\n    work\n    confirmed\n    id\n  }\n  validFrom\n  validTo\n  verifiedAt\n  freshness\n  staleReasons\n  needsCheck\n  checkId\n  owner\n  fileOwnedPath\n  revision\n  retireReason\n  cards(first: 50) {\n    id\n    slug\n    realPath\n  }\n  cardCount\n  chain(cap: 20) {\n    older {\n      id\n      displayId\n      text\n    }\n    newer {\n      id\n      displayId\n      text\n      validTo\n    }\n    capped\n  }\n  conflict {\n    id\n    rowId\n    hubText\n    fileText\n    notice\n    detectedAt\n    revision\n    choices\n    kind\n    card {\n      id\n      slug\n      realPath\n    }\n  }\n  lastChange: history(first: 1) {\n    edges {\n      node {\n        seq\n        op\n        changes {\n          field\n        }\n        by {\n          at\n          agent\n          session\n          account\n          model\n        }\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "a0c4a21bd1f936f9fb97c3e4b773f2a7";

export default node;

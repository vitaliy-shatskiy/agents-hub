/**
 * @generated SignedSource<<912c35516d5106ccc2206c02f0016f14>>
 * @relayHash 44629ee0dc08ff4da0743eb9dbd1553f
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID d92a0bb393f93ea03c6d58f2ab8762d7f6ae1b48a9d5083c707f9cf59a8817a6

import { ConcreteRequest } from 'relay-runtime';
import { FragmentRefs } from "relay-runtime";
export type FactPatchInput = {
  howToApply?: string | null | undefined;
  kind?: string | null | undefined;
  text?: string | null | undefined;
  why?: string | null | undefined;
};
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useFactEditUpdateMutation$variables = {
  id: string;
  patch: FactPatchInput;
  revision: number;
  scope: FactScopeInput;
};
export type useFactEditUpdateMutation$data = {
  readonly updateFact: {
    readonly fact: {
      readonly displayId: string;
      readonly id: string;
      readonly " $fragmentSpreads": FragmentRefs<"FactCard_fact">;
    };
    readonly superseded: {
      readonly displayId: string;
      readonly id: string;
      readonly " $fragmentSpreads": FragmentRefs<"FactCard_fact">;
    } | null | undefined;
  };
};
export type useFactEditUpdateMutation = {
  response: useFactEditUpdateMutation$data;
  variables: useFactEditUpdateMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "id"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "patch"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "revision"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v4 = [
  {
    "kind": "Variable",
    "name": "id",
    "variableName": "id"
  },
  {
    "kind": "Variable",
    "name": "patch",
    "variableName": "patch"
  },
  {
    "kind": "Variable",
    "name": "revision",
    "variableName": "revision"
  },
  {
    "kind": "Variable",
    "name": "scope",
    "variableName": "scope"
  }
],
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "displayId",
  "storageKey": null
},
v7 = [
  (v5/*:: as any*/),
  (v6/*:: as any*/),
  {
    "args": null,
    "kind": "FragmentSpread",
    "name": "FactCard_fact"
  }
],
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "text",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v12 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "validTo",
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "revision",
  "storageKey": null
},
v14 = [
  (v5/*:: as any*/),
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
],
v15 = [
  (v5/*:: as any*/),
  (v6/*:: as any*/),
  (v8/*:: as any*/),
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "type",
    "storageKey": null
  },
  (v9/*:: as any*/),
  (v10/*:: as any*/),
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "why",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "howToApply",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "orgName",
    "storageKey": null
  },
  (v11/*:: as any*/),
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
      (v11/*:: as any*/),
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "confirmed",
        "storageKey": null
      },
      (v5/*:: as any*/)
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
  (v12/*:: as any*/),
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
  (v13/*:: as any*/),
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
    "selections": (v14/*:: as any*/),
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
    "args": [
      {
        "kind": "Literal",
        "name": "cap",
        "value": 20
      }
    ],
    "concreteType": "FactChain",
    "kind": "LinkedField",
    "name": "chain",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "Fact",
        "kind": "LinkedField",
        "name": "older",
        "plural": true,
        "selections": [
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v10/*:: as any*/)
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "Fact",
        "kind": "LinkedField",
        "name": "newer",
        "plural": true,
        "selections": [
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v10/*:: as any*/),
          (v12/*:: as any*/)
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
    "alias": null,
    "args": null,
    "concreteType": "FactConflict",
    "kind": "LinkedField",
    "name": "conflict",
    "plural": false,
    "selections": [
      (v5/*:: as any*/),
      (v8/*:: as any*/),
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
      (v13/*:: as any*/),
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "choices",
        "storageKey": null
      },
      (v9/*:: as any*/),
      {
        "alias": null,
        "args": null,
        "concreteType": "MemoryCard",
        "kind": "LinkedField",
        "name": "card",
        "plural": false,
        "selections": (v14/*:: as any*/),
        "storageKey": null
      }
    ],
    "storageKey": null
  },
  {
    "alias": "lastChange",
    "args": [
      {
        "kind": "Literal",
        "name": "first",
        "value": 1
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
              }
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ],
    "storageKey": "history(first:1)"
  }
];
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "useFactEditUpdateMutation",
    "selections": [
      {
        "alias": null,
        "args": (v4/*:: as any*/),
        "concreteType": "FactWrite",
        "kind": "LinkedField",
        "name": "updateFact",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "fact",
            "plural": false,
            "selections": (v7/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "superseded",
            "plural": false,
            "selections": (v7/*:: as any*/),
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ],
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v2/*:: as any*/),
      (v1/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useFactEditUpdateMutation",
    "selections": [
      {
        "alias": null,
        "args": (v4/*:: as any*/),
        "concreteType": "FactWrite",
        "kind": "LinkedField",
        "name": "updateFact",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "fact",
            "plural": false,
            "selections": (v15/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "superseded",
            "plural": false,
            "selections": (v15/*:: as any*/),
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "44629ee0dc08ff4da0743eb9dbd1553f",
    "id": "d92a0bb393f93ea03c6d58f2ab8762d7f6ae1b48a9d5083c707f9cf59a8817a6",
    "metadata": {},
    "name": "useFactEditUpdateMutation",
    "operationKind": "mutation",
    "text": "mutation useFactEditUpdateMutation(\n  $id: ID!\n  $revision: Long!\n  $patch: FactPatchInput!\n  $scope: FactScopeInput!\n) {\n  updateFact(id: $id, revision: $revision, patch: $patch, scope: $scope) {\n    fact {\n      id\n      displayId\n      ...FactCard_fact\n    }\n    superseded {\n      id\n      displayId\n      ...FactCard_fact\n    }\n  }\n}\n\nfragment FactCard_fact on Fact {\n  id\n  rowId\n  displayId\n  type\n  kind\n  text\n  why\n  howToApply\n  orgName\n  work\n  project {\n    key\n    name\n    colourSlot\n    work\n    confirmed\n    id\n  }\n  validFrom\n  validTo\n  verifiedAt\n  freshness\n  staleReasons\n  needsCheck\n  checkId\n  owner\n  fileOwnedPath\n  revision\n  retireReason\n  cards(first: 50) {\n    id\n    slug\n    realPath\n  }\n  cardCount\n  chain(cap: 20) {\n    older {\n      id\n      displayId\n      text\n    }\n    newer {\n      id\n      displayId\n      text\n      validTo\n    }\n    capped\n  }\n  conflict {\n    id\n    rowId\n    hubText\n    fileText\n    notice\n    detectedAt\n    revision\n    choices\n    kind\n    card {\n      id\n      slug\n      realPath\n    }\n  }\n  lastChange: history(first: 1) {\n    edges {\n      node {\n        seq\n        op\n        changes {\n          field\n        }\n        by {\n          at\n          agent\n          session\n          account\n          model\n        }\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "f5e2685bb6f0afdf9c2114e51306543a";

export default node;

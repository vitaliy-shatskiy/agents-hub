/**
 * @generated SignedSource<<53b6e18613c507ae256474e965f019f5>>
 * @relayHash 6bcd233ad8e2f903b92188de84539dc7
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 4da2b6a3bce3b02a1a935c76c7518e9023c95d9ca3ffbb05c1ecb42813ff0be0

import { ConcreteRequest } from 'relay-runtime';
import { FragmentRefs } from "relay-runtime";
export type FactGroup = "EVERYWHERE" | "ORGANISATION" | "OWN" | "PERSONAL" | "%future added value";
export type FactType = "FEEDBACK" | "PROJECT" | "REFERENCE" | "USER" | "%future added value";
export type FactFilterInput = {
  card?: string | null | undefined;
  conflictsOnly?: boolean;
  fileOwnedOnly?: boolean;
  includeRetired?: boolean;
  needsCheckOnly?: boolean;
  personal?: boolean;
  scope: FactScopeInput;
  staleOnly?: boolean;
  text?: string | null | undefined;
  types?: ReadonlyArray<FactType> | null | undefined;
};
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type LiveFactsQuery$variables = {
  afterSeq: number;
  filter: FactFilterInput;
  scope: FactScopeInput;
  untilSeq: number;
};
export type LiveFactsQuery$data = {
  readonly changedFacts: {
    readonly facts: ReadonlyArray<{
      readonly fact: {
        readonly conflict: {
          readonly id: string;
        } | null | undefined;
        readonly id: string;
        readonly revision: number;
        readonly supersededBy: {
          readonly id: string;
        } | null | undefined;
        readonly " $fragmentSpreads": FragmentRefs<"FactInspector_fact">;
      };
      readonly group: FactGroup;
      readonly matches: boolean;
      readonly orderKey: {
        readonly ordinal: number;
        readonly rowId: number;
        readonly stale: boolean;
        readonly updatedAt: string;
      };
    }>;
    readonly truncated: boolean;
    readonly untilSeq: number;
  };
  readonly " $fragmentSpreads": FragmentRefs<"FactTree_data">;
};
export type LiveFactsQuery = {
  response: LiveFactsQuery$data;
  variables: LiveFactsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "afterSeq"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "filter"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "untilSeq"
},
v4 = {
  "kind": "Variable",
  "name": "filter",
  "variableName": "filter"
},
v5 = [
  {
    "kind": "Variable",
    "name": "afterSeq",
    "variableName": "afterSeq"
  },
  (v4/*:: as any*/),
  {
    "kind": "Variable",
    "name": "untilSeq",
    "variableName": "untilSeq"
  }
],
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "untilSeq",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "truncated",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "matches",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "group",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "stale",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v12 = {
  "alias": null,
  "args": null,
  "concreteType": "FactOrderKey",
  "kind": "LinkedField",
  "name": "orderKey",
  "plural": false,
  "selections": [
    (v10/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "updatedAt",
      "storageKey": null
    },
    (v11/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "ordinal",
      "storageKey": null
    }
  ],
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v14 = [
  (v13/*:: as any*/)
],
v15 = {
  "alias": null,
  "args": null,
  "concreteType": "Fact",
  "kind": "LinkedField",
  "name": "supersededBy",
  "plural": false,
  "selections": (v14/*:: as any*/),
  "storageKey": null
},
v16 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "revision",
  "storageKey": null
},
v17 = {
  "alias": null,
  "args": null,
  "concreteType": "FactConflict",
  "kind": "LinkedField",
  "name": "conflict",
  "plural": false,
  "selections": (v14/*:: as any*/),
  "storageKey": null
},
v18 = {
  "kind": "Variable",
  "name": "scope",
  "variableName": "scope"
},
v19 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "type",
  "storageKey": null
},
v20 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v21 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "orgName",
  "storageKey": null
},
v22 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v23 = {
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
    (v22/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "confirmed",
      "storageKey": null
    },
    (v13/*:: as any*/)
  ],
  "storageKey": null
},
v24 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "needsCheck",
  "storageKey": null
},
v25 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "owner",
  "storageKey": null
},
v26 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "slug",
  "storageKey": null
};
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
    "name": "LiveFactsQuery",
    "selections": [
      {
        "alias": null,
        "args": (v5/*:: as any*/),
        "concreteType": "ChangedFacts",
        "kind": "LinkedField",
        "name": "changedFacts",
        "plural": false,
        "selections": [
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "ChangedFact",
            "kind": "LinkedField",
            "name": "facts",
            "plural": true,
            "selections": [
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              (v12/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Fact",
                "kind": "LinkedField",
                "name": "fact",
                "plural": false,
                "selections": [
                  (v13/*:: as any*/),
                  (v15/*:: as any*/),
                  {
                    "args": null,
                    "kind": "FragmentSpread",
                    "name": "FactInspector_fact"
                  },
                  (v16/*:: as any*/),
                  (v17/*:: as any*/)
                ],
                "storageKey": null
              }
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "args": [
          (v4/*:: as any*/),
          (v18/*:: as any*/)
        ],
        "kind": "FragmentSpread",
        "name": "FactTree_data"
      }
    ],
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v3/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "LiveFactsQuery",
    "selections": [
      {
        "alias": null,
        "args": (v5/*:: as any*/),
        "concreteType": "ChangedFacts",
        "kind": "LinkedField",
        "name": "changedFacts",
        "plural": false,
        "selections": [
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "ChangedFact",
            "kind": "LinkedField",
            "name": "facts",
            "plural": true,
            "selections": [
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              (v12/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Fact",
                "kind": "LinkedField",
                "name": "fact",
                "plural": false,
                "selections": [
                  (v13/*:: as any*/),
                  (v15/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "kind": "ScalarField",
                    "name": "displayId",
                    "storageKey": null
                  },
                  (v19/*:: as any*/),
                  (v20/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "kind": "ScalarField",
                    "name": "text",
                    "storageKey": null
                  },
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
                  (v21/*:: as any*/),
                  (v22/*:: as any*/),
                  (v23/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "concreteType": "FactSource",
                    "kind": "LinkedField",
                    "name": "source",
                    "plural": false,
                    "selections": [
                      (v20/*:: as any*/),
                      {
                        "alias": null,
                        "args": null,
                        "kind": "ScalarField",
                        "name": "ref",
                        "storageKey": null
                      }
                    ],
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
                  (v24/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "kind": "ScalarField",
                    "name": "checkId",
                    "storageKey": null
                  },
                  (v25/*:: as any*/),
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
                    "name": "cardCount",
                    "storageKey": null
                  },
                  {
                    "alias": null,
                    "args": [
                      {
                        "kind": "Literal",
                        "name": "first",
                        "value": 5
                      }
                    ],
                    "concreteType": "MemoryCard",
                    "kind": "LinkedField",
                    "name": "cards",
                    "plural": true,
                    "selections": [
                      (v13/*:: as any*/),
                      (v26/*:: as any*/)
                    ],
                    "storageKey": "cards(first:5)"
                  },
                  {
                    "alias": null,
                    "args": null,
                    "kind": "ScalarField",
                    "name": "retireReason",
                    "storageKey": null
                  },
                  (v16/*:: as any*/),
                  (v17/*:: as any*/)
                ],
                "storageKey": null
              }
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": [
          (v18/*:: as any*/)
        ],
        "concreteType": "MemoryCardList",
        "kind": "LinkedField",
        "name": "memoryCards",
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
            "concreteType": "MemoryCard",
            "kind": "LinkedField",
            "name": "items",
            "plural": true,
            "selections": [
              (v13/*:: as any*/),
              (v11/*:: as any*/),
              (v26/*:: as any*/),
              (v19/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "facts",
                "storageKey": null
              },
              (v10/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "differs",
                "storageKey": null
              },
              (v22/*:: as any*/),
              (v21/*:: as any*/),
              (v25/*:: as any*/),
              (v23/*:: as any*/)
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": [
          (v4/*:: as any*/)
        ],
        "concreteType": "FactCounts",
        "kind": "LinkedField",
        "name": "factCounts",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "total",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GroupCount",
            "kind": "LinkedField",
            "name": "byGroup",
            "plural": true,
            "selections": [
              (v9/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "count",
                "storageKey": null
              }
            ],
            "storageKey": null
          },
          (v10/*:: as any*/),
          (v24/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "conflicts",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "fileOwned",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "personalShown",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "retired",
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "6bcd233ad8e2f903b92188de84539dc7",
    "id": "4da2b6a3bce3b02a1a935c76c7518e9023c95d9ca3ffbb05c1ecb42813ff0be0",
    "metadata": {},
    "name": "LiveFactsQuery",
    "operationKind": "query",
    "text": "query LiveFactsQuery(\n  $afterSeq: Long!\n  $untilSeq: Long!\n  $filter: FactFilterInput!\n  $scope: FactScopeInput!\n) {\n  changedFacts(afterSeq: $afterSeq, untilSeq: $untilSeq, filter: $filter) {\n    untilSeq\n    truncated\n    facts {\n      matches\n      group\n      orderKey {\n        stale\n        updatedAt\n        rowId\n        ordinal\n      }\n      fact {\n        id\n        supersededBy {\n          id\n        }\n        ...FactInspector_fact\n        revision\n        conflict {\n          id\n        }\n      }\n    }\n  }\n  ...FactTree_data_udutv\n}\n\nfragment FactInspector_fact on Fact {\n  id\n  displayId\n  type\n  kind\n  text\n  why\n  howToApply\n  orgName\n  work\n  project {\n    key\n    name\n    colourSlot\n    work\n    confirmed\n    id\n  }\n  source {\n    kind\n    ref\n  }\n  verifiedAt\n  freshness\n  staleReasons\n  needsCheck\n  checkId\n  owner\n  fileOwnedPath\n  cardCount\n  cards(first: 5) {\n    id\n    slug\n  }\n  retireReason\n}\n\nfragment FactTree_data_udutv on Query {\n  memoryCards(scope: $scope) {\n    totalCount\n    items {\n      id\n      rowId\n      slug\n      type\n      facts\n      stale\n      differs\n      work\n      orgName\n      owner\n      project {\n        key\n        name\n        colourSlot\n        work\n        confirmed\n        id\n      }\n    }\n  }\n  factCounts(filter: $filter) {\n    total\n    byGroup {\n      group\n      count\n    }\n    stale\n    needsCheck\n    conflicts\n    fileOwned\n    personalShown\n    retired\n  }\n}\n"
  }
};
})();

(node as any).hash = "ec1cecff2d1d7168c47ff8b1e7b15a0f";

export default node;

/**
 * @generated SignedSource<<2b33a07f2d5288ecc1ab202b02a6157e>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderFragment } from 'relay-runtime';
export type CardOwner = "FILE" | "HUB" | "NONE" | "%future added value";
export type ConflictKeep = "DATABASE" | "FILE" | "RETIRE_AGAIN" | "%future added value";
export type FactType = "FEEDBACK" | "PROJECT" | "REFERENCE" | "USER" | "%future added value";
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
import { FragmentRefs } from "relay-runtime";
export type FactCard_fact$data = {
  readonly cardCount: number;
  readonly cards: ReadonlyArray<{
    readonly id: string;
    readonly realPath: string;
    readonly slug: string;
  }>;
  readonly chain: {
    readonly capped: boolean;
    readonly newer: ReadonlyArray<{
      readonly displayId: string;
      readonly id: string;
      readonly text: string;
      readonly validTo: string | null | undefined;
    }>;
    readonly older: ReadonlyArray<{
      readonly displayId: string;
      readonly id: string;
      readonly text: string;
    }>;
  };
  readonly checkId: string | null | undefined;
  readonly conflict: {
    readonly card: {
      readonly id: string;
      readonly realPath: string;
      readonly slug: string;
    };
    readonly choices: ReadonlyArray<ConflictKeep>;
    readonly detectedAt: string;
    readonly fileText: string | null | undefined;
    readonly hubText: string | null | undefined;
    readonly id: string;
    readonly kind: string;
    readonly notice: string;
    readonly revision: number;
    readonly rowId: number;
  } | null | undefined;
  readonly displayId: string;
  readonly fileOwnedPath: string | null | undefined;
  readonly freshness: Freshness;
  readonly howToApply: string | null | undefined;
  readonly id: string;
  readonly kind: string | null | undefined;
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
        readonly changes: ReadonlyArray<{
          readonly field: string;
        }>;
        readonly op: string;
        readonly seq: number;
      };
    }>;
  };
  readonly needsCheck: boolean;
  readonly orgName: string;
  readonly owner: CardOwner;
  readonly project: {
    readonly colourSlot: number | null | undefined;
    readonly confirmed: boolean;
    readonly key: string;
    readonly name: string;
    readonly work: boolean;
  } | null | undefined;
  readonly retireReason: string | null | undefined;
  readonly revision: number;
  readonly rowId: number;
  readonly staleReasons: ReadonlyArray<string>;
  readonly text: string;
  readonly type: FactType;
  readonly validFrom: string;
  readonly validTo: string | null | undefined;
  readonly verifiedAt: string | null | undefined;
  readonly why: string | null | undefined;
  readonly work: boolean;
  readonly " $fragmentType": "FactCard_fact";
};
export type FactCard_fact$key = {
  readonly " $data"?: FactCard_fact$data;
  readonly " $fragmentSpreads": FragmentRefs<"FactCard_fact">;
};

const node: ReaderFragment = (function(){
var v0 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v1 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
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
  "name": "kind",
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
  "name": "work",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "validTo",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "revision",
  "storageKey": null
},
v8 = [
  (v0/*:: as any*/),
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
  "argumentDefinitions": [],
  "kind": "Fragment",
  "metadata": null,
  "name": "FactCard_fact",
  "selections": [
    (v0/*:: as any*/),
    (v1/*:: as any*/),
    (v2/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "type",
      "storageKey": null
    },
    (v3/*:: as any*/),
    (v4/*:: as any*/),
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
    (v5/*:: as any*/),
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
        (v5/*:: as any*/),
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "confirmed",
          "storageKey": null
        }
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
    (v6/*:: as any*/),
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
    (v7/*:: as any*/),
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
      "selections": (v8/*:: as any*/),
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
            (v0/*:: as any*/),
            (v2/*:: as any*/),
            (v4/*:: as any*/)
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
            (v0/*:: as any*/),
            (v2/*:: as any*/),
            (v4/*:: as any*/),
            (v6/*:: as any*/)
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
        (v0/*:: as any*/),
        (v1/*:: as any*/),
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
        (v7/*:: as any*/),
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "choices",
          "storageKey": null
        },
        (v3/*:: as any*/),
        {
          "alias": null,
          "args": null,
          "concreteType": "MemoryCard",
          "kind": "LinkedField",
          "name": "card",
          "plural": false,
          "selections": (v8/*:: as any*/),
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
  ],
  "type": "Fact",
  "abstractKey": null
};
})();

(node as any).hash = "454f0ed971de8a9a42b3fae2762551f4";

export default node;

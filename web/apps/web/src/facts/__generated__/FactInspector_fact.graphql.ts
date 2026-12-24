/**
 * @generated SignedSource<<3a6e5e985dd731500aaa714f2f93282b>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderFragment } from 'relay-runtime';
export type CardOwner = "FILE" | "HUB" | "NONE" | "%future added value";
export type FactType = "FEEDBACK" | "PROJECT" | "REFERENCE" | "USER" | "%future added value";
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
import { FragmentRefs } from "relay-runtime";
export type FactInspector_fact$data = {
  readonly cardCount: number;
  readonly cards: ReadonlyArray<{
    readonly id: string;
    readonly slug: string;
  }>;
  readonly checkId: string | null | undefined;
  readonly displayId: string;
  readonly fileOwnedPath: string | null | undefined;
  readonly freshness: Freshness;
  readonly howToApply: string | null | undefined;
  readonly id: string;
  readonly kind: string | null | undefined;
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
  readonly source: {
    readonly kind: string;
    readonly ref: string | null | undefined;
  };
  readonly staleReasons: ReadonlyArray<string>;
  readonly text: string;
  readonly type: FactType;
  readonly verifiedAt: string | null | undefined;
  readonly why: string | null | undefined;
  readonly work: boolean;
  readonly " $fragmentType": "FactInspector_fact";
};
export type FactInspector_fact$key = {
  readonly " $data"?: FactInspector_fact$data;
  readonly " $fragmentSpreads": FragmentRefs<"FactInspector_fact">;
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
  "name": "kind",
  "storageKey": null
},
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
};
return {
  "argumentDefinitions": [],
  "kind": "Fragment",
  "metadata": null,
  "name": "FactInspector_fact",
  "selections": [
    (v0/*:: as any*/),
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
      "name": "type",
      "storageKey": null
    },
    (v1/*:: as any*/),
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
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "orgName",
      "storageKey": null
    },
    (v2/*:: as any*/),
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
        (v2/*:: as any*/),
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
      "concreteType": "FactSource",
      "kind": "LinkedField",
      "name": "source",
      "plural": false,
      "selections": [
        (v1/*:: as any*/),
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
        (v0/*:: as any*/),
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "slug",
          "storageKey": null
        }
      ],
      "storageKey": "cards(first:5)"
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "retireReason",
      "storageKey": null
    }
  ],
  "type": "Fact",
  "abstractKey": null
};
})();

(node as any).hash = "9808bb0068acdbaec622211c3b21fc27";

export default node;

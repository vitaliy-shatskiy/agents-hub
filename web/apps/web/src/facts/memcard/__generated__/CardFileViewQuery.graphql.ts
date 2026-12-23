/**
 * @generated SignedSource<<da4e3a0ca70a8e7a1616b003004ec49b>>
 * @relayHash cbac07a224d5e3b2643a132470e2c7bd
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID ba352a75ba90fc2a4aa4cbf492b47529ec21314bb6a26ffa675936d24f2509c7

import { ConcreteRequest } from 'relay-runtime';
export type CardOwner = "FILE" | "HUB" | "NONE" | "%future added value";
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type CardFileViewQuery$variables = {
  card: string;
  scope: FactScopeInput;
};
export type CardFileViewQuery$data = {
  readonly cardFile: {
    readonly bytesBase64: string | null | undefined;
    readonly card: {
      readonly id: string;
      readonly owner: CardOwner;
      readonly realPath: string;
      readonly slug: string;
    };
    readonly description: string | null | undefined;
    readonly endsWithNewline: boolean;
    readonly equal: boolean;
    readonly firstDifference: {
      readonly actual: string;
      readonly expected: string;
      readonly line: number;
      readonly reason: string;
    } | null | undefined;
    readonly generated: string;
    readonly hasBom: boolean;
    readonly lineEnding: string;
    readonly missing: boolean;
    readonly name: string | null | undefined;
    readonly sha256: string | null | undefined;
    readonly size: number;
    readonly spans: ReadonlyArray<{
      readonly fact: {
        readonly displayId: string;
        readonly freshness: Freshness;
        readonly id: string;
      };
      readonly firstLine: number;
      readonly lastLine: number;
    }>;
    readonly tooLarge: boolean;
    readonly type: string | null | undefined;
    readonly unreadable: string | null | undefined;
  };
};
export type CardFileViewQuery = {
  response: CardFileViewQuery$data;
  variables: CardFileViewQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "card"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "scope"
  }
],
v1 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "card",
        "variableName": "card"
      },
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "CardFile",
    "kind": "LinkedField",
    "name": "cardFile",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "MemoryCard",
        "kind": "LinkedField",
        "name": "card",
        "plural": false,
        "selections": [
          (v1/*:: as any*/),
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
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "owner",
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "bytesBase64",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "sha256",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "size",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "tooLarge",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "missing",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "unreadable",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "hasBom",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "lineEnding",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "endsWithNewline",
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
        "name": "type",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "description",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "generated",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "equal",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "RoundTripDiff",
        "kind": "LinkedField",
        "name": "firstDifference",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "line",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "expected",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "actual",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "reason",
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "FactSpan",
        "kind": "LinkedField",
        "name": "spans",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "firstLine",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "lastLine",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "fact",
            "plural": false,
            "selections": [
              (v1/*:: as any*/),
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
                "name": "freshness",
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
    "name": "CardFileViewQuery",
    "selections": (v2/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "CardFileViewQuery",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "cbac07a224d5e3b2643a132470e2c7bd",
    "id": "ba352a75ba90fc2a4aa4cbf492b47529ec21314bb6a26ffa675936d24f2509c7",
    "metadata": {},
    "name": "CardFileViewQuery",
    "operationKind": "query",
    "text": "query CardFileViewQuery(\n  $card: ID!\n  $scope: FactScopeInput!\n) {\n  cardFile(card: $card, scope: $scope) {\n    card {\n      id\n      slug\n      realPath\n      owner\n    }\n    bytesBase64\n    sha256\n    size\n    tooLarge\n    missing\n    unreadable\n    hasBom\n    lineEnding\n    endsWithNewline\n    name\n    type\n    description\n    generated\n    equal\n    firstDifference {\n      line\n      expected\n      actual\n      reason\n    }\n    spans {\n      firstLine\n      lastLine\n      fact {\n        id\n        displayId\n        freshness\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "4560860e5baf631187bb6ed394fbe138";

export default node;

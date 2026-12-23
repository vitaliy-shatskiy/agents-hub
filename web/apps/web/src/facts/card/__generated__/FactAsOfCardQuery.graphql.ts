/**
 * @generated SignedSource<<00db3d8a0b4d8691bf3e391fa291cc43>>
 * @relayHash d122c3882ce09d68df8b9dcb1277f0ea
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 4b6ac95c45cc515aff2530d71b2ff6d4ef882fe8f9a053522f31bbd7d28b1be8

import { ConcreteRequest } from 'relay-runtime';
export type FactType = "FEEDBACK" | "PROJECT" | "REFERENCE" | "USER" | "%future added value";
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type FactAsOfCardQuery$variables = {
  at: string;
  displayId: string;
  scope: FactScopeInput;
};
export type FactAsOfCardQuery$data = {
  readonly fact: {
    readonly asOf: {
      readonly at: string;
      readonly freshness: Freshness;
      readonly howToApply: string | null | undefined;
      readonly kind: string | null | undefined;
      readonly retireReason: string | null | undefined;
      readonly revision: number;
      readonly seq: number;
      readonly staleReasons: ReadonlyArray<string>;
      readonly text: string;
      readonly type: FactType;
      readonly validFrom: string;
      readonly validTo: string | null | undefined;
      readonly verifiedAt: string | null | undefined;
      readonly why: string | null | undefined;
    } | null | undefined;
    readonly chain: {
      readonly older: ReadonlyArray<{
        readonly displayId: string;
        readonly id: string;
        readonly text: string;
      }>;
    };
    readonly displayId: string;
    readonly freshness: Freshness;
    readonly howToApply: string | null | undefined;
    readonly id: string;
    readonly kind: string | null | undefined;
    readonly retireReason: string | null | undefined;
    readonly staleReasons: ReadonlyArray<string>;
    readonly text: string;
    readonly type: FactType;
    readonly validFrom: string;
    readonly validTo: string | null | undefined;
    readonly verifiedAt: string | null | undefined;
    readonly why: string | null | undefined;
  } | null | undefined;
};
export type FactAsOfCardQuery = {
  response: FactAsOfCardQuery$data;
  variables: FactAsOfCardQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "at"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "displayId"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "displayId",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "type",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "text",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "why",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "howToApply",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "validFrom",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "validTo",
  "storageKey": null
},
v12 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "verifiedAt",
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "freshness",
  "storageKey": null
},
v14 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "staleReasons",
  "storageKey": null
},
v15 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "retireReason",
  "storageKey": null
},
v16 = [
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
      (v3/*:: as any*/),
      (v4/*:: as any*/),
      (v5/*:: as any*/),
      (v6/*:: as any*/),
      (v7/*:: as any*/),
      (v8/*:: as any*/),
      (v9/*:: as any*/),
      (v10/*:: as any*/),
      (v11/*:: as any*/),
      (v12/*:: as any*/),
      (v13/*:: as any*/),
      (v14/*:: as any*/),
      (v15/*:: as any*/),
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
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v7/*:: as any*/)
            ],
            "storageKey": null
          }
        ],
        "storageKey": "chain(cap:20)"
      },
      {
        "alias": null,
        "args": [
          {
            "kind": "Variable",
            "name": "at",
            "variableName": "at"
          }
        ],
        "concreteType": "FactVersion",
        "kind": "LinkedField",
        "name": "asOf",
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
            "name": "at",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "revision",
            "storageKey": null
          },
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          (v8/*:: as any*/),
          (v9/*:: as any*/),
          (v10/*:: as any*/),
          (v11/*:: as any*/),
          (v12/*:: as any*/),
          (v13/*:: as any*/),
          (v14/*:: as any*/),
          (v15/*:: as any*/)
        ],
        "storageKey": null
      }
    ],
    "storageKey": null
  }
];
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "FactAsOfCardQuery",
    "selections": (v16/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "FactAsOfCardQuery",
    "selections": (v16/*:: as any*/)
  },
  "params": {
    "cacheID": "d122c3882ce09d68df8b9dcb1277f0ea",
    "id": "4b6ac95c45cc515aff2530d71b2ff6d4ef882fe8f9a053522f31bbd7d28b1be8",
    "metadata": {},
    "name": "FactAsOfCardQuery",
    "operationKind": "query",
    "text": "query FactAsOfCardQuery(\n  $displayId: String!\n  $scope: FactScopeInput!\n  $at: DateTime!\n) {\n  fact(displayId: $displayId, scope: $scope) {\n    id\n    displayId\n    type\n    kind\n    text\n    why\n    howToApply\n    validFrom\n    validTo\n    verifiedAt\n    freshness\n    staleReasons\n    retireReason\n    chain(cap: 20) {\n      older {\n        id\n        displayId\n        text\n      }\n    }\n    asOf(at: $at) {\n      seq\n      at\n      revision\n      type\n      kind\n      text\n      why\n      howToApply\n      validFrom\n      validTo\n      verifiedAt\n      freshness\n      staleReasons\n      retireReason\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "b7e38f550e87637d669c53013c225082";

export default node;

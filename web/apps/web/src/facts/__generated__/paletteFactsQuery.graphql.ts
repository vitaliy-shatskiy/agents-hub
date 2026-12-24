/**
 * @generated SignedSource<<948af83d91757622163a13091e05a540>>
 * @relayHash da6546b06ce11fb62066141a6d212252
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 6ca40de44e9e7ea5f1ea5ecf455f408d091582c3c112d33d40b18e205fa1511f

import { ConcreteRequest } from 'relay-runtime';
export type FactOrder = "CARD_ORDER" | "STALE_FIRST" | "%future added value";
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
export type paletteFactsQuery$variables = {
  filter: FactFilterInput;
  first: number;
  orderBy: FactOrder;
};
export type paletteFactsQuery$data = {
  readonly facts: {
    readonly edges: ReadonlyArray<{
      readonly node: {
        readonly displayId: string;
        readonly text: string;
      };
    }>;
  };
};
export type paletteFactsQuery = {
  response: paletteFactsQuery$data;
  variables: paletteFactsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "filter"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "first"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "orderBy"
},
v3 = [
  {
    "kind": "Variable",
    "name": "filter",
    "variableName": "filter"
  },
  {
    "kind": "Variable",
    "name": "first",
    "variableName": "first"
  },
  {
    "kind": "Variable",
    "name": "orderBy",
    "variableName": "orderBy"
  }
],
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
  "name": "text",
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "paletteFactsQuery",
    "selections": [
      {
        "alias": null,
        "args": (v3/*:: as any*/),
        "concreteType": "FactConnection",
        "kind": "LinkedField",
        "name": "facts",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "FactEdge",
            "kind": "LinkedField",
            "name": "edges",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "Fact",
                "kind": "LinkedField",
                "name": "node",
                "plural": false,
                "selections": [
                  (v4/*:: as any*/),
                  (v5/*:: as any*/)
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
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v2/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "paletteFactsQuery",
    "selections": [
      {
        "alias": null,
        "args": (v3/*:: as any*/),
        "concreteType": "FactConnection",
        "kind": "LinkedField",
        "name": "facts",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "FactEdge",
            "kind": "LinkedField",
            "name": "edges",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "Fact",
                "kind": "LinkedField",
                "name": "node",
                "plural": false,
                "selections": [
                  (v4/*:: as any*/),
                  (v5/*:: as any*/),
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
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "da6546b06ce11fb62066141a6d212252",
    "id": "6ca40de44e9e7ea5f1ea5ecf455f408d091582c3c112d33d40b18e205fa1511f",
    "metadata": {},
    "name": "paletteFactsQuery",
    "operationKind": "query",
    "text": "query paletteFactsQuery(\n  $filter: FactFilterInput!\n  $orderBy: FactOrder!\n  $first: Int!\n) {\n  facts(filter: $filter, orderBy: $orderBy, first: $first) {\n    edges {\n      node {\n        displayId\n        text\n        id\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "00efb7169cb12c335cb632f4a70a9dda";

export default node;

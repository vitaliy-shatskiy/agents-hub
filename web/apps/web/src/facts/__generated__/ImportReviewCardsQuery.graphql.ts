/**
 * @generated SignedSource<<d498249ab27ec9f31bbb8f82131c72ae>>
 * @relayHash ad2d5acb8d9aef6412f93f44d4fcab82
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID c9898eefe0f161eb25227811890d268acf91773f6d8c1d35e86b369d656b2690

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type ImportReviewCardsQuery$variables = {
  scope: FactScopeInput;
};
export type ImportReviewCardsQuery$data = {
  readonly memoryCards: {
    readonly items: ReadonlyArray<{
      readonly id: string;
      readonly realPath: string;
    }>;
    readonly totalCount: number;
  };
};
export type ImportReviewCardsQuery = {
  response: ImportReviewCardsQuery$data;
  variables: ImportReviewCardsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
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
        "name": "scope",
        "variableName": "scope"
      }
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
            "name": "realPath",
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
    "name": "ImportReviewCardsQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "ImportReviewCardsQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "ad2d5acb8d9aef6412f93f44d4fcab82",
    "id": "c9898eefe0f161eb25227811890d268acf91773f6d8c1d35e86b369d656b2690",
    "metadata": {},
    "name": "ImportReviewCardsQuery",
    "operationKind": "query",
    "text": "query ImportReviewCardsQuery(\n  $scope: FactScopeInput!\n) {\n  memoryCards(scope: $scope) {\n    totalCount\n    items {\n      id\n      realPath\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "cfd079c33854c3abfd2c4127a5922df1";

export default node;

/**
 * @generated SignedSource<<e396afc334aeb84120bcd06db150b856>>
 * @relayHash 1cf37faf205868bd489a34ead09b77a6
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 16653ff556c17b6e91c4bba5dbf1d5b1548d966107e81f07798c384eccb4faf8

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type ImportReviewFileQuery$variables = {
  card: string;
  scope: FactScopeInput;
};
export type ImportReviewFileQuery$data = {
  readonly cardFile: {
    readonly bytesBase64: string | null | undefined;
    readonly missing: boolean;
    readonly sha256: string | null | undefined;
    readonly tooLarge: boolean;
    readonly unreadable: string | null | undefined;
  };
};
export type ImportReviewFileQuery = {
  response: ImportReviewFileQuery$data;
  variables: ImportReviewFileQuery$variables;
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
v1 = [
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
    "name": "ImportReviewFileQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "ImportReviewFileQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "1cf37faf205868bd489a34ead09b77a6",
    "id": "16653ff556c17b6e91c4bba5dbf1d5b1548d966107e81f07798c384eccb4faf8",
    "metadata": {},
    "name": "ImportReviewFileQuery",
    "operationKind": "query",
    "text": "query ImportReviewFileQuery(\n  $card: ID!\n  $scope: FactScopeInput!\n) {\n  cardFile(card: $card, scope: $scope) {\n    bytesBase64\n    sha256\n    tooLarge\n    missing\n    unreadable\n  }\n}\n"
  }
};
})();

(node as any).hash = "556752017ee96ce618b7fde5d0c5ddc4";

export default node;

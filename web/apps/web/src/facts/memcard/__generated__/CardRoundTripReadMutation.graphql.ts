/**
 * @generated SignedSource<<298925424e94b08714c81a4c62dcdce5>>
 * @relayHash 2cf8e0883a4caac4747d1646d5117b73
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 34c6dc8604820dfc23c6ba17e22c78f7c8cbaa0ffe1810b112d2b6752158f07e

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type CardRoundTripReadMutation$variables = {
  card: string;
  scope: FactScopeInput;
};
export type CardRoundTripReadMutation$data = {
  readonly readCardFile: {
    readonly changed: boolean;
    readonly file: {
      readonly equal: boolean;
      readonly generated: string;
      readonly sha256: string | null | undefined;
    };
  };
};
export type CardRoundTripReadMutation = {
  response: CardRoundTripReadMutation$data;
  variables: CardRoundTripReadMutation$variables;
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
    "concreteType": "CardRead",
    "kind": "LinkedField",
    "name": "readCardFile",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "changed",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "CardFile",
        "kind": "LinkedField",
        "name": "file",
        "plural": false,
        "selections": [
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
            "name": "equal",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "generated",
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
    "name": "CardRoundTripReadMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "CardRoundTripReadMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "2cf8e0883a4caac4747d1646d5117b73",
    "id": "34c6dc8604820dfc23c6ba17e22c78f7c8cbaa0ffe1810b112d2b6752158f07e",
    "metadata": {},
    "name": "CardRoundTripReadMutation",
    "operationKind": "mutation",
    "text": "mutation CardRoundTripReadMutation(\n  $card: ID!\n  $scope: FactScopeInput!\n) {\n  readCardFile(card: $card, scope: $scope) {\n    changed\n    file {\n      sha256\n      equal\n      generated\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "2b97a468e4a5f34227816c87d62e9f7a";

export default node;

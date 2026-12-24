/**
 * @generated SignedSource<<5a2d8c112cb9185fafbc7b59d7d84b17>>
 * @relayHash 102dcf33c55045a15cfd2c72c36db828
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 30577afacef88a32bd53c59149eb95a2c7d6163ee587095fdef02b0bf5856ab7

import { ConcreteRequest } from 'relay-runtime';
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
export type FactHeaderCheckMutation$variables = {
  id: string;
};
export type FactHeaderCheckMutation$data = {
  readonly runFactCheck: {
    readonly detail: string;
    readonly fact: {
      readonly checkId: string | null | undefined;
      readonly freshness: Freshness;
      readonly id: string;
      readonly needsCheck: boolean;
      readonly revision: number;
      readonly staleReasons: ReadonlyArray<string>;
      readonly verifiedAt: string | null | undefined;
    };
    readonly holds: boolean;
  };
};
export type FactHeaderCheckMutation = {
  response: FactHeaderCheckMutation$data;
  variables: FactHeaderCheckMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "id"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      }
    ],
    "concreteType": "CheckRun",
    "kind": "LinkedField",
    "name": "runFactCheck",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "holds",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "detail",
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
            "name": "revision",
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
    "name": "FactHeaderCheckMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "FactHeaderCheckMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "102dcf33c55045a15cfd2c72c36db828",
    "id": "30577afacef88a32bd53c59149eb95a2c7d6163ee587095fdef02b0bf5856ab7",
    "metadata": {},
    "name": "FactHeaderCheckMutation",
    "operationKind": "mutation",
    "text": "mutation FactHeaderCheckMutation(\n  $id: ID!\n) {\n  runFactCheck(id: $id) {\n    holds\n    detail\n    fact {\n      id\n      revision\n      verifiedAt\n      freshness\n      staleReasons\n      needsCheck\n      checkId\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "ead4f5692d6b0f5d1e88334f9eb691b6";

export default node;

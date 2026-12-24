/**
 * @generated SignedSource<<2b1c0eeb67f40a6cde616adb60a3262f>>
 * @relayHash d30d46d6f5884ca5da1db3bdc9f6c5ba
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 7da5fd66a7e022cf3c32b07b4bef66dc19b7d7c284f5c922f58f586a67267535

import { ConcreteRequest } from 'relay-runtime';
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
export type FactListCheckMutation$variables = {
  id: string;
};
export type FactListCheckMutation$data = {
  readonly runFactCheck: {
    readonly detail: string;
    readonly fact: {
      readonly checkId: string | null | undefined;
      readonly freshness: Freshness;
      readonly id: string;
      readonly revision: number;
      readonly staleReasons: ReadonlyArray<string>;
      readonly verifiedAt: string | null | undefined;
    };
    readonly holds: boolean;
  };
};
export type FactListCheckMutation = {
  response: FactListCheckMutation$data;
  variables: FactListCheckMutation$variables;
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
    "name": "FactListCheckMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "FactListCheckMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "d30d46d6f5884ca5da1db3bdc9f6c5ba",
    "id": "7da5fd66a7e022cf3c32b07b4bef66dc19b7d7c284f5c922f58f586a67267535",
    "metadata": {},
    "name": "FactListCheckMutation",
    "operationKind": "mutation",
    "text": "mutation FactListCheckMutation(\n  $id: ID!\n) {\n  runFactCheck(id: $id) {\n    holds\n    detail\n    fact {\n      id\n      revision\n      verifiedAt\n      freshness\n      staleReasons\n      checkId\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "73308c06517105905939ad4325c4d144";

export default node;

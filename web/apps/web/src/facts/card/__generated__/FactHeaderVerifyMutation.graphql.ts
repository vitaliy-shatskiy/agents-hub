/**
 * @generated SignedSource<<e5c5d98c39f120c79ad54e7e921fd782>>
 * @relayHash 16771e08945a8900413bf342bc14481e
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 89861d30db5fa49b13403adbafd4bf9f6fbd6a99c43c534d3c95fd095023b004

import { ConcreteRequest } from 'relay-runtime';
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
export type FactHeaderVerifyMutation$variables = {
  id: string;
};
export type FactHeaderVerifyMutation$data = {
  readonly markFactVerified: {
    readonly checkId: string | null | undefined;
    readonly freshness: Freshness;
    readonly id: string;
    readonly needsCheck: boolean;
    readonly revision: number;
    readonly staleReasons: ReadonlyArray<string>;
    readonly verifiedAt: string | null | undefined;
  };
};
export type FactHeaderVerifyMutation = {
  response: FactHeaderVerifyMutation$data;
  variables: FactHeaderVerifyMutation$variables;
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
    "concreteType": "Fact",
    "kind": "LinkedField",
    "name": "markFactVerified",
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
];
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "FactHeaderVerifyMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "FactHeaderVerifyMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "16771e08945a8900413bf342bc14481e",
    "id": "89861d30db5fa49b13403adbafd4bf9f6fbd6a99c43c534d3c95fd095023b004",
    "metadata": {},
    "name": "FactHeaderVerifyMutation",
    "operationKind": "mutation",
    "text": "mutation FactHeaderVerifyMutation(\n  $id: ID!\n) {\n  markFactVerified(id: $id) {\n    id\n    revision\n    verifiedAt\n    freshness\n    staleReasons\n    needsCheck\n    checkId\n  }\n}\n"
  }
};
})();

(node as any).hash = "9324084330a4a7dcee7e7287808c3693";

export default node;

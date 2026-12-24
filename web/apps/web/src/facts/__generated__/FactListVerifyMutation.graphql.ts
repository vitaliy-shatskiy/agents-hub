/**
 * @generated SignedSource<<647c73efe761692da2dff982ad8048a6>>
 * @relayHash 2fc5631c3cb4289fe9f31d2c1671dfdd
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 833f2bf5bc135099451debf3a40bd2237456c00b66ef595badbb1d553738628e

import { ConcreteRequest } from 'relay-runtime';
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
export type FactListVerifyMutation$variables = {
  id: string;
};
export type FactListVerifyMutation$data = {
  readonly markFactVerified: {
    readonly checkId: string | null | undefined;
    readonly freshness: Freshness;
    readonly id: string;
    readonly revision: number;
    readonly staleReasons: ReadonlyArray<string>;
    readonly verifiedAt: string | null | undefined;
  };
};
export type FactListVerifyMutation = {
  response: FactListVerifyMutation$data;
  variables: FactListVerifyMutation$variables;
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
    "name": "FactListVerifyMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "FactListVerifyMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "2fc5631c3cb4289fe9f31d2c1671dfdd",
    "id": "833f2bf5bc135099451debf3a40bd2237456c00b66ef595badbb1d553738628e",
    "metadata": {},
    "name": "FactListVerifyMutation",
    "operationKind": "mutation",
    "text": "mutation FactListVerifyMutation(\n  $id: ID!\n) {\n  markFactVerified(id: $id) {\n    id\n    revision\n    verifiedAt\n    freshness\n    staleReasons\n    checkId\n  }\n}\n"
  }
};
})();

(node as any).hash = "601fc87657d56f21f2d396a1bf40cfc2";

export default node;

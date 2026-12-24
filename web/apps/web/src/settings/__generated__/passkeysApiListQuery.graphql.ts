/**
 * @generated SignedSource<<cc5d9bf7dd47d9a9042d9537dff58b4b>>
 * @relayHash fde77ec7899994fd3f5990f50bd7e2e7
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 529a5504750f2daf7b058f881dddd715eae18af9aa99714ffafa82c1cefd3d3a

import { ConcreteRequest } from 'relay-runtime';
export type passkeysApiListQuery$variables = Record<PropertyKey, never>;
export type passkeysApiListQuery$data = {
  readonly passkeys: {
    readonly hostnames: number;
    readonly items: ReadonlyArray<{
      readonly createdAt: string;
      readonly credentialId: string;
      readonly hostname: string;
      readonly id: string;
      readonly lastUsedAt: string | null | undefined;
      readonly name: string | null | undefined;
      readonly removable: boolean;
      readonly thisSession: boolean;
    }>;
  };
};
export type passkeysApiListQuery = {
  response: passkeysApiListQuery$data;
  variables: passkeysApiListQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "alias": null,
    "args": null,
    "concreteType": "PasskeyList",
    "kind": "LinkedField",
    "name": "passkeys",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "hostnames",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "Passkey",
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
            "name": "credentialId",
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
            "name": "hostname",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "createdAt",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "lastUsedAt",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "thisSession",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "removable",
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
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "passkeysApiListQuery",
    "selections": (v0/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "passkeysApiListQuery",
    "selections": (v0/*:: as any*/)
  },
  "params": {
    "cacheID": "fde77ec7899994fd3f5990f50bd7e2e7",
    "id": "529a5504750f2daf7b058f881dddd715eae18af9aa99714ffafa82c1cefd3d3a",
    "metadata": {},
    "name": "passkeysApiListQuery",
    "operationKind": "query",
    "text": "query passkeysApiListQuery {\n  passkeys {\n    hostnames\n    items {\n      id\n      credentialId\n      name\n      hostname\n      createdAt\n      lastUsedAt\n      thisSession\n      removable\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "048b1eaf7080a4f02aefffecbf400179";

export default node;

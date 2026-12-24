/**
 * @generated SignedSource<<074bbf5e7951028c9e3b2af890a70fc5>>
 * @relayHash 599785dede57a9b5307af48cf6ea64ad
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 5cd3f18060a50eb1727a66193a4395961d8c7ec686a81f8d53d847d6aa97547b

import { ConcreteRequest } from 'relay-runtime';
export type passkeysApiRemoveMutation$variables = {
  grant: string;
  id: string;
};
export type passkeysApiRemoveMutation$data = {
  readonly removePasskey: {
    readonly hostname: string;
    readonly name: string | null | undefined;
    readonly thisSession: boolean;
  };
};
export type passkeysApiRemoveMutation = {
  response: passkeysApiRemoveMutation$data;
  variables: passkeysApiRemoveMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "grant"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "id"
},
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "grant",
        "variableName": "grant"
      },
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      }
    ],
    "concreteType": "RemovedPasskey",
    "kind": "LinkedField",
    "name": "removePasskey",
    "plural": false,
    "selections": [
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
        "name": "thisSession",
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
      (v1/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "passkeysApiRemoveMutation",
    "selections": (v2/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v1/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "passkeysApiRemoveMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "599785dede57a9b5307af48cf6ea64ad",
    "id": "5cd3f18060a50eb1727a66193a4395961d8c7ec686a81f8d53d847d6aa97547b",
    "metadata": {},
    "name": "passkeysApiRemoveMutation",
    "operationKind": "mutation",
    "text": "mutation passkeysApiRemoveMutation(\n  $id: ID!\n  $grant: String!\n) {\n  removePasskey(id: $id, grant: $grant) {\n    name\n    hostname\n    thisSession\n  }\n}\n"
  }
};
})();

(node as any).hash = "2af7125faec6a65a92d29868597687cc";

export default node;

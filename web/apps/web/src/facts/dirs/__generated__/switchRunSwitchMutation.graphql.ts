/**
 * @generated SignedSource<<88a0f2ed0726632105b8a10aa64c0cf5>>
 * @relayHash ae0da7bb9d9cabd35af9b093dfa982e3
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID fb2134d4f0479df096776ebe23ce881c9c09b00398191da1bd28613845baae65

import { ConcreteRequest } from 'relay-runtime';
export type DirectoryState = "NOT_IMPORTED" | "SHADOW" | "SWITCHED" | "SWITCHING" | "%future added value";
export type switchRunSwitchMutation$variables = {
  grant: string;
  id: string;
};
export type switchRunSwitchMutation$data = {
  readonly switchDirectory: {
    readonly id: string;
    readonly state: DirectoryState;
  };
};
export type switchRunSwitchMutation = {
  response: switchRunSwitchMutation$data;
  variables: switchRunSwitchMutation$variables;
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
    "concreteType": "MemoryDirectory",
    "kind": "LinkedField",
    "name": "switchDirectory",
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
        "name": "state",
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
    "name": "switchRunSwitchMutation",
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
    "name": "switchRunSwitchMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "ae0da7bb9d9cabd35af9b093dfa982e3",
    "id": "fb2134d4f0479df096776ebe23ce881c9c09b00398191da1bd28613845baae65",
    "metadata": {},
    "name": "switchRunSwitchMutation",
    "operationKind": "mutation",
    "text": "mutation switchRunSwitchMutation(\n  $id: ID!\n  $grant: String!\n) {\n  switchDirectory(id: $id, grant: $grant) {\n    id\n    state\n  }\n}\n"
  }
};
})();

(node as any).hash = "6a5e8dd03b6e80d68ec8296985a3a76a";

export default node;

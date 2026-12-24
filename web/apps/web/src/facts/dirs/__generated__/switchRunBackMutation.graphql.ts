/**
 * @generated SignedSource<<acbe5dc32db4aa7d4851cd837185d74b>>
 * @relayHash 514634e3f873964bfd637a03dcfe5412
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 494a59871e699bef7707ff06852eb671f729db066484ed121240e95ade083de5

import { ConcreteRequest } from 'relay-runtime';
export type DirectoryState = "NOT_IMPORTED" | "SHADOW" | "SWITCHED" | "SWITCHING" | "%future added value";
export type switchRunBackMutation$variables = {
  grant: string;
  id: string;
};
export type switchRunBackMutation$data = {
  readonly switchBackDirectory: {
    readonly id: string;
    readonly state: DirectoryState;
  };
};
export type switchRunBackMutation = {
  response: switchRunBackMutation$data;
  variables: switchRunBackMutation$variables;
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
    "name": "switchBackDirectory",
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
    "name": "switchRunBackMutation",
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
    "name": "switchRunBackMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "514634e3f873964bfd637a03dcfe5412",
    "id": "494a59871e699bef7707ff06852eb671f729db066484ed121240e95ade083de5",
    "metadata": {},
    "name": "switchRunBackMutation",
    "operationKind": "mutation",
    "text": "mutation switchRunBackMutation(\n  $id: ID!\n  $grant: String!\n) {\n  switchBackDirectory(id: $id, grant: $grant) {\n    id\n    state\n  }\n}\n"
  }
};
})();

(node as any).hash = "54fc1265df461b00bfcf6214a6622858";

export default node;

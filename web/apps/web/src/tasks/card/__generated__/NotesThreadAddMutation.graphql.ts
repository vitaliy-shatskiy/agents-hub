/**
 * @generated SignedSource<<1c47bc956b17bebe2faf3a1382b1682d>>
 * @relayHash 7ae16d36fa3d6fa7138b40ab173ab93d
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 64696b5016b90306c69972cb52596b24807bf1bc950963aec59059a234736548

import { ConcreteRequest } from 'relay-runtime';
export type NotesThreadAddMutation$variables = {
  id: string;
  key: string;
  revision: number;
  text: string;
};
export type NotesThreadAddMutation$data = {
  readonly addTaskNote: {
    readonly id: string;
    readonly revision: number;
    readonly updatedAt: string;
  };
};
export type NotesThreadAddMutation = {
  response: NotesThreadAddMutation$data;
  variables: NotesThreadAddMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "id"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "key"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "revision"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "text"
},
v4 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      },
      {
        "kind": "Variable",
        "name": "key",
        "variableName": "key"
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      },
      {
        "kind": "Variable",
        "name": "text",
        "variableName": "text"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "addTaskNote",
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
        "name": "updatedAt",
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
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "NotesThreadAddMutation",
    "selections": (v4/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v2/*:: as any*/),
      (v3/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "NotesThreadAddMutation",
    "selections": (v4/*:: as any*/)
  },
  "params": {
    "cacheID": "7ae16d36fa3d6fa7138b40ab173ab93d",
    "id": "64696b5016b90306c69972cb52596b24807bf1bc950963aec59059a234736548",
    "metadata": {},
    "name": "NotesThreadAddMutation",
    "operationKind": "mutation",
    "text": "mutation NotesThreadAddMutation(\n  $id: ID!\n  $revision: Long!\n  $text: String!\n  $key: String!\n) {\n  addTaskNote(id: $id, revision: $revision, text: $text, key: $key) {\n    id\n    revision\n    updatedAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "81cb897fdae92945192e8ab4525df519";

export default node;

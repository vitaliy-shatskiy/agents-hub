/**
 * @generated SignedSource<<118add49aaa8c2d19ae573c349f0cfbc>>
 * @relayHash a96bd9f1d631468c55ccd46b2a5c036f
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 1ae11aaeb0f612355a89ce2219784ed0ee6232ca615dae43bb8f0a6ec4381fc7

import { ConcreteRequest } from 'relay-runtime';
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type CloseDuplicateDialogMutation$variables = {
  id: string;
  original: string;
  revision: number;
};
export type CloseDuplicateDialogMutation$data = {
  readonly closeAsDuplicate: {
    readonly id: string;
    readonly isBlocked: boolean;
    readonly revision: number;
    readonly status: TaskStatus;
    readonly storedStatus: TaskStatus;
    readonly updatedAt: string;
  };
};
export type CloseDuplicateDialogMutation = {
  response: CloseDuplicateDialogMutation$data;
  variables: CloseDuplicateDialogMutation$variables;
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
  "name": "original"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "revision"
},
v3 = [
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
        "name": "original",
        "variableName": "original"
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "closeAsDuplicate",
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
        "name": "status",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "storedStatus",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "isBlocked",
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
      (v2/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "CloseDuplicateDialogMutation",
    "selections": (v3/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v2/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "CloseDuplicateDialogMutation",
    "selections": (v3/*:: as any*/)
  },
  "params": {
    "cacheID": "a96bd9f1d631468c55ccd46b2a5c036f",
    "id": "1ae11aaeb0f612355a89ce2219784ed0ee6232ca615dae43bb8f0a6ec4381fc7",
    "metadata": {},
    "name": "CloseDuplicateDialogMutation",
    "operationKind": "mutation",
    "text": "mutation CloseDuplicateDialogMutation(\n  $id: ID!\n  $revision: Long!\n  $original: String!\n) {\n  closeAsDuplicate(id: $id, revision: $revision, original: $original) {\n    id\n    status\n    storedStatus\n    isBlocked\n    revision\n    updatedAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "f436dfc75a1ab36426d4dab4d8c60760";

export default node;

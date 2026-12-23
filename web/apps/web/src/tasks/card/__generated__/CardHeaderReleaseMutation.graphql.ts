/**
 * @generated SignedSource<<2b4e32a6e49ead8f21552651807f00aa>>
 * @relayHash abaf819d98fec9dda19963ec0679680d
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 0774b88e9ca405771a9d5b66b473c27239ce202ed186be38449ac06165168258

import { ConcreteRequest } from 'relay-runtime';
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type CardHeaderReleaseMutation$variables = {
  id: string;
  revision: number;
};
export type CardHeaderReleaseMutation$data = {
  readonly releaseTask: {
    readonly claimedBy: string | null | undefined;
    readonly id: string;
    readonly revision: number;
    readonly status: TaskStatus;
    readonly storedStatus: TaskStatus;
    readonly updatedAt: string;
  };
};
export type CardHeaderReleaseMutation = {
  response: CardHeaderReleaseMutation$data;
  variables: CardHeaderReleaseMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "id"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "revision"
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
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "releaseTask",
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
        "name": "claimedBy",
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
        "name": "updatedAt",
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
    "name": "CardHeaderReleaseMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "CardHeaderReleaseMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "abaf819d98fec9dda19963ec0679680d",
    "id": "0774b88e9ca405771a9d5b66b473c27239ce202ed186be38449ac06165168258",
    "metadata": {},
    "name": "CardHeaderReleaseMutation",
    "operationKind": "mutation",
    "text": "mutation CardHeaderReleaseMutation(\n  $id: ID!\n  $revision: Long!\n) {\n  releaseTask(id: $id, revision: $revision) {\n    id\n    revision\n    claimedBy\n    status\n    storedStatus\n    updatedAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "73cac8acb05e3f9fa2787ff98223d4bc";

export default node;

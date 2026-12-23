/**
 * @generated SignedSource<<6e8b51b5edfbb73ddf8e4187b6cb48bb>>
 * @relayHash 7c53492ea93760960c5ce4ad08828f04
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 08e69469f19a3b5bb1cf751e485a6a5e69bee89f734f1cfaddb5319681a674e8

import { ConcreteRequest } from 'relay-runtime';
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type useStatusChangeSetMutation$variables = {
  deferUntil?: string | null | undefined;
  id: string;
  revision: number;
  status: TaskStatus;
};
export type useStatusChangeSetMutation$data = {
  readonly setTaskStatus: {
    readonly deferUntil: string | null | undefined;
    readonly id: string;
    readonly isBlocked: boolean;
    readonly revision: number;
    readonly status: TaskStatus;
    readonly storedStatus: TaskStatus;
    readonly updatedAt: string;
  };
};
export type useStatusChangeSetMutation = {
  response: useStatusChangeSetMutation$data;
  variables: useStatusChangeSetMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "deferUntil"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "id"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "revision"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "status"
},
v4 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "deferUntil",
        "variableName": "deferUntil"
      },
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      },
      {
        "kind": "Variable",
        "name": "status",
        "variableName": "status"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "setTaskStatus",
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
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "deferUntil",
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
    "name": "useStatusChangeSetMutation",
    "selections": (v4/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v3/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useStatusChangeSetMutation",
    "selections": (v4/*:: as any*/)
  },
  "params": {
    "cacheID": "7c53492ea93760960c5ce4ad08828f04",
    "id": "08e69469f19a3b5bb1cf751e485a6a5e69bee89f734f1cfaddb5319681a674e8",
    "metadata": {},
    "name": "useStatusChangeSetMutation",
    "operationKind": "mutation",
    "text": "mutation useStatusChangeSetMutation(\n  $id: ID!\n  $revision: Long!\n  $status: TaskStatus!\n  $deferUntil: DateTime\n) {\n  setTaskStatus(id: $id, revision: $revision, status: $status, deferUntil: $deferUntil) {\n    id\n    status\n    storedStatus\n    isBlocked\n    revision\n    updatedAt\n    deferUntil\n  }\n}\n"
  }
};
})();

(node as any).hash = "8a35bcf5a190c7c4c3a7f89196ec02ac";

export default node;

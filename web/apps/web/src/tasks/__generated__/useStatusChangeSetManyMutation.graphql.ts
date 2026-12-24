/**
 * @generated SignedSource<<cf21123c2064e578c09f2ed48c71bcd0>>
 * @relayHash 5d105088aed68e50dff1f2d1bdb4a882
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 564e4e6e8eee375fa7161d9bcbcf35f73548c025513dc291a9c1d95d6054a02c

import { ConcreteRequest } from 'relay-runtime';
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type TaskAtInput = {
  id: string;
  revision: number;
};
export type useStatusChangeSetManyMutation$variables = {
  status: TaskStatus;
  tasks: ReadonlyArray<TaskAtInput>;
};
export type useStatusChangeSetManyMutation$data = {
  readonly setTasksStatus: ReadonlyArray<{
    readonly id: string;
    readonly isBlocked: boolean;
    readonly revision: number;
    readonly status: TaskStatus;
    readonly storedStatus: TaskStatus;
    readonly updatedAt: string;
  }>;
};
export type useStatusChangeSetManyMutation = {
  response: useStatusChangeSetManyMutation$data;
  variables: useStatusChangeSetManyMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "status"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "tasks"
},
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "status",
        "variableName": "status"
      },
      {
        "kind": "Variable",
        "name": "tasks",
        "variableName": "tasks"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "setTasksStatus",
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
      (v1/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "useStatusChangeSetManyMutation",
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
    "name": "useStatusChangeSetManyMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "5d105088aed68e50dff1f2d1bdb4a882",
    "id": "564e4e6e8eee375fa7161d9bcbcf35f73548c025513dc291a9c1d95d6054a02c",
    "metadata": {},
    "name": "useStatusChangeSetManyMutation",
    "operationKind": "mutation",
    "text": "mutation useStatusChangeSetManyMutation(\n  $tasks: [TaskAtInput!]!\n  $status: TaskStatus!\n) {\n  setTasksStatus(tasks: $tasks, status: $status) {\n    id\n    status\n    storedStatus\n    isBlocked\n    revision\n    updatedAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "83b6e99903df60db0d9b7c79d23a6768";

export default node;

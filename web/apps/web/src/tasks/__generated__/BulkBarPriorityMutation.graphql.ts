/**
 * @generated SignedSource<<9456df7a56d02ddb853415b555e93c53>>
 * @relayHash 72e61b62c6071718a1e9eb0eea9960f0
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 9fb404347923f2f679c3ef1f84a685c3e0d2ea663519dff8f54e06e7cf9ec3a3

import { ConcreteRequest } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskAtInput = {
  id: string;
  revision: number;
};
export type BulkBarPriorityMutation$variables = {
  priority: Priority;
  tasks: ReadonlyArray<TaskAtInput>;
};
export type BulkBarPriorityMutation$data = {
  readonly setTasksPriority: ReadonlyArray<{
    readonly id: string;
    readonly priority: Priority;
    readonly revision: number;
    readonly updatedAt: string;
  }>;
};
export type BulkBarPriorityMutation = {
  response: BulkBarPriorityMutation$data;
  variables: BulkBarPriorityMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "priority"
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
        "name": "priority",
        "variableName": "priority"
      },
      {
        "kind": "Variable",
        "name": "tasks",
        "variableName": "tasks"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "setTasksPriority",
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
        "name": "priority",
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
    "name": "BulkBarPriorityMutation",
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
    "name": "BulkBarPriorityMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "72e61b62c6071718a1e9eb0eea9960f0",
    "id": "9fb404347923f2f679c3ef1f84a685c3e0d2ea663519dff8f54e06e7cf9ec3a3",
    "metadata": {},
    "name": "BulkBarPriorityMutation",
    "operationKind": "mutation",
    "text": "mutation BulkBarPriorityMutation(\n  $tasks: [TaskAtInput!]!\n  $priority: Priority!\n) {\n  setTasksPriority(tasks: $tasks, priority: $priority) {\n    id\n    priority\n    revision\n    updatedAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "553f432c89d52d2a1c6f920731393fcb";

export default node;

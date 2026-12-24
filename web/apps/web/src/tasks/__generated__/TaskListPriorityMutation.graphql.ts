/**
 * @generated SignedSource<<c58301fa64a900a7ff0f24a95a60f698>>
 * @relayHash 968c3d8ad87e16c93cac19521e47395c
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 68213bc5c81b2eb4624cdca9e0fb8ad4c9959ef7714e80d396affa566d3182ac

import { ConcreteRequest } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskListPriorityMutation$variables = {
  id: string;
  priority: Priority;
  revision: number;
};
export type TaskListPriorityMutation$data = {
  readonly updateTask: {
    readonly id: string;
    readonly priority: Priority;
    readonly revision: number;
    readonly updatedAt: string;
  };
};
export type TaskListPriorityMutation = {
  response: TaskListPriorityMutation$data;
  variables: TaskListPriorityMutation$variables;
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
  "name": "priority"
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
        "fields": [
          {
            "kind": "Variable",
            "name": "priority",
            "variableName": "priority"
          }
        ],
        "kind": "ObjectValue",
        "name": "patch"
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "updateTask",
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
      (v1/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "TaskListPriorityMutation",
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
    "name": "TaskListPriorityMutation",
    "selections": (v3/*:: as any*/)
  },
  "params": {
    "cacheID": "968c3d8ad87e16c93cac19521e47395c",
    "id": "68213bc5c81b2eb4624cdca9e0fb8ad4c9959ef7714e80d396affa566d3182ac",
    "metadata": {},
    "name": "TaskListPriorityMutation",
    "operationKind": "mutation",
    "text": "mutation TaskListPriorityMutation(\n  $id: ID!\n  $revision: Long!\n  $priority: Priority!\n) {\n  updateTask(id: $id, revision: $revision, patch: {priority: $priority}) {\n    id\n    priority\n    revision\n    updatedAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "2a8b8bdc2ab0f132763587595e3803b4";

export default node;

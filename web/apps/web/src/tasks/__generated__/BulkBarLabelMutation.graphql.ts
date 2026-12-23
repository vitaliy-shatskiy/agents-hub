/**
 * @generated SignedSource<<090aaf4f0544454a95c572d65211a8f7>>
 * @relayHash dfa7a238b127129106b823b6216f1eaf
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 485e806066cccf7af5498b36eb8acef6ba3b40258e609cbeb3801a773a0df7de

import { ConcreteRequest } from 'relay-runtime';
export type TaskAtInput = {
  id: string;
  revision: number;
};
export type BulkBarLabelMutation$variables = {
  label: string;
  present: boolean;
  tasks: ReadonlyArray<TaskAtInput>;
};
export type BulkBarLabelMutation$data = {
  readonly setTasksLabel: ReadonlyArray<{
    readonly id: string;
    readonly labels: ReadonlyArray<string>;
    readonly revision: number;
    readonly updatedAt: string;
    readonly waitingForOwner: boolean;
  }>;
};
export type BulkBarLabelMutation = {
  response: BulkBarLabelMutation$data;
  variables: BulkBarLabelMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "label"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "present"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "tasks"
},
v3 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "label",
        "variableName": "label"
      },
      {
        "kind": "Variable",
        "name": "present",
        "variableName": "present"
      },
      {
        "kind": "Variable",
        "name": "tasks",
        "variableName": "tasks"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "setTasksLabel",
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
        "name": "labels",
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
        "name": "waitingForOwner",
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
    "name": "BulkBarLabelMutation",
    "selections": (v3/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v2/*:: as any*/),
      (v0/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "BulkBarLabelMutation",
    "selections": (v3/*:: as any*/)
  },
  "params": {
    "cacheID": "dfa7a238b127129106b823b6216f1eaf",
    "id": "485e806066cccf7af5498b36eb8acef6ba3b40258e609cbeb3801a773a0df7de",
    "metadata": {},
    "name": "BulkBarLabelMutation",
    "operationKind": "mutation",
    "text": "mutation BulkBarLabelMutation(\n  $tasks: [TaskAtInput!]!\n  $label: String!\n  $present: Boolean!\n) {\n  setTasksLabel(tasks: $tasks, label: $label, present: $present) {\n    id\n    labels\n    revision\n    updatedAt\n    waitingForOwner\n  }\n}\n"
  }
};
})();

(node as any).hash = "dcd50e0d04673ee4e5151fe91019eb83";

export default node;

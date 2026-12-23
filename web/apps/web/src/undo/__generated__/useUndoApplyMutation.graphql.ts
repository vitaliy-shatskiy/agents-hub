/**
 * @generated SignedSource<<4423a2a2c5a08577c2167c6bdc16c99c>>
 * @relayHash b3e3b85be538f0c626d42f0d7b94534e
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 73a3b05ef693b1746b7a31d812d6b72c9e26bae8a31cc5d7a2c305cda0956b09

import { ConcreteRequest } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type UndoDirection = "REDO" | "UNDO" | "%future added value";
export type UndoStepInput = {
  confirmed?: ReadonlyArray<UndoFieldInput> | null | undefined;
  tasks: ReadonlyArray<TaskAtInput>;
  writeId: number;
};
export type TaskAtInput = {
  id: string;
  revision: number;
};
export type UndoFieldInput = {
  entity: string;
  entityId: number;
  field: string;
};
export type useUndoApplyMutation$variables = {
  direction: UndoDirection;
  key: string;
  steps: ReadonlyArray<UndoStepInput>;
};
export type useUndoApplyMutation$data = {
  readonly applyUndo: {
    readonly kept: number;
    readonly reverted: number;
    readonly tasks: ReadonlyArray<{
      readonly acceptance: string | null | undefined;
      readonly claimedBy: string | null | undefined;
      readonly closedAt: string | null | undefined;
      readonly closedReason: string | null | undefined;
      readonly deferUntil: string | null | undefined;
      readonly description: string | null | undefined;
      readonly design: string | null | undefined;
      readonly dueAt: string | null | undefined;
      readonly hours: number | null | undefined;
      readonly id: string;
      readonly isBlocked: boolean;
      readonly labels: ReadonlyArray<string>;
      readonly priority: Priority;
      readonly revision: number;
      readonly size: TaskSize | null | undefined;
      readonly status: TaskStatus;
      readonly storedStatus: TaskStatus;
      readonly title: string;
      readonly updatedAt: string;
    }>;
  };
};
export type useUndoApplyMutation = {
  response: useUndoApplyMutation$data;
  variables: useUndoApplyMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "direction"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "key"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "steps"
},
v3 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "direction",
        "variableName": "direction"
      },
      {
        "kind": "Variable",
        "name": "key",
        "variableName": "key"
      },
      {
        "kind": "Variable",
        "name": "steps",
        "variableName": "steps"
      }
    ],
    "concreteType": "UndoResult",
    "kind": "LinkedField",
    "name": "applyUndo",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "reverted",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "kept",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "tasks",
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
            "name": "title",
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
            "name": "priority",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "size",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "hours",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "description",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "design",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "acceptance",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "deferUntil",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "dueAt",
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
            "name": "closedAt",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "closedReason",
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
          }
        ],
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
    "name": "useUndoApplyMutation",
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
    "name": "useUndoApplyMutation",
    "selections": (v3/*:: as any*/)
  },
  "params": {
    "cacheID": "b3e3b85be538f0c626d42f0d7b94534e",
    "id": "73a3b05ef693b1746b7a31d812d6b72c9e26bae8a31cc5d7a2c305cda0956b09",
    "metadata": {},
    "name": "useUndoApplyMutation",
    "operationKind": "mutation",
    "text": "mutation useUndoApplyMutation(\n  $direction: UndoDirection!\n  $steps: [UndoStepInput!]!\n  $key: String!\n) {\n  applyUndo(direction: $direction, steps: $steps, key: $key) {\n    reverted\n    kept\n    tasks {\n      id\n      title\n      status\n      storedStatus\n      isBlocked\n      priority\n      size\n      hours\n      description\n      design\n      acceptance\n      deferUntil\n      dueAt\n      claimedBy\n      closedAt\n      closedReason\n      labels\n      revision\n      updatedAt\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "71729e247c74c2ff46fcbffc38cbc804";

export default node;

/**
 * @generated SignedSource<<7794e9a3c906fc2f2335d13072e0afe6>>
 * @relayHash 32b000672d6068e5fae107667a51cb87
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 2c0018a6d6baeeb46148b69874867ceb315775088483f4842d800b804a02ec79

import { ConcreteRequest } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskField = "ACCEPTANCE" | "DEFER_UNTIL" | "DESCRIPTION" | "DESIGN" | "DUE_AT" | "HOURS" | "SIZE" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type TaskPatchInput = {
  acceptance?: string | null | undefined;
  clear?: ReadonlyArray<TaskField> | null | undefined;
  deferUntil?: string | null | undefined;
  description?: string | null | undefined;
  design?: string | null | undefined;
  dueAt?: string | null | undefined;
  hours?: number | null | undefined;
  priority?: Priority | null | undefined;
  size?: TaskSize | null | undefined;
  title?: string | null | undefined;
  type?: string | null | undefined;
};
export type useFieldEditUpdateMutation$variables = {
  id: string;
  patch: TaskPatchInput;
  revision: number;
};
export type useFieldEditUpdateMutation$data = {
  readonly updateTask: {
    readonly acceptance: string | null | undefined;
    readonly deferUntil: string | null | undefined;
    readonly description: string | null | undefined;
    readonly design: string | null | undefined;
    readonly dueAt: string | null | undefined;
    readonly id: string;
    readonly priority: Priority;
    readonly revision: number;
    readonly stats: {
      readonly lastChange: {
        readonly account: string | null | undefined;
        readonly agent: string | null | undefined;
        readonly at: string;
        readonly model: string | null | undefined;
        readonly session: string | null | undefined;
      };
      readonly versions: number;
    };
    readonly title: string;
    readonly updatedAt: string;
  };
};
export type useFieldEditUpdateMutation = {
  response: useFieldEditUpdateMutation$data;
  variables: useFieldEditUpdateMutation$variables;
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
  "name": "patch"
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
        "name": "patch",
        "variableName": "patch"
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
        "name": "title",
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
        "name": "priority",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "TaskStats",
        "kind": "LinkedField",
        "name": "stats",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "Provenance",
            "kind": "LinkedField",
            "name": "lastChange",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "at",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "agent",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "session",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "account",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "model",
                "storageKey": null
              }
            ],
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "versions",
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
    "name": "useFieldEditUpdateMutation",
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
    "name": "useFieldEditUpdateMutation",
    "selections": (v3/*:: as any*/)
  },
  "params": {
    "cacheID": "32b000672d6068e5fae107667a51cb87",
    "id": "2c0018a6d6baeeb46148b69874867ceb315775088483f4842d800b804a02ec79",
    "metadata": {},
    "name": "useFieldEditUpdateMutation",
    "operationKind": "mutation",
    "text": "mutation useFieldEditUpdateMutation(\n  $id: ID!\n  $revision: Long!\n  $patch: TaskPatchInput!\n) {\n  updateTask(id: $id, revision: $revision, patch: $patch) {\n    id\n    revision\n    updatedAt\n    title\n    description\n    design\n    acceptance\n    deferUntil\n    dueAt\n    priority\n    stats {\n      lastChange {\n        at\n        agent\n        session\n        account\n        model\n      }\n      versions\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "dc8bcffc9b849d904a9b88abee6828c1";

export default node;

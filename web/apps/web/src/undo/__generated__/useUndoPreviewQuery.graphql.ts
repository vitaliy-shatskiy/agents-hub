/**
 * @generated SignedSource<<f048ee6dc50f534cb9554ba90b61b686>>
 * @relayHash 02b0d22492dd384331824dae0a1d83af
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID bf10009d05a1922ca2c6cc08d7400c08e6c4529cf5068b357f0b45d245fa1d90

import { ConcreteRequest } from 'relay-runtime';
export type UndoChangeKind = "CREATE" | "FIELD" | "REMOVAL" | "STATUS" | "%future added value";
export type UndoDirection = "REDO" | "UNDO" | "%future added value";
export type useUndoPreviewQuery$variables = {
  direction: UndoDirection;
  steps: number;
};
export type useUndoPreviewQuery$data = {
  readonly undoPreview: {
    readonly capReached: boolean;
    readonly more: boolean;
    readonly steps: ReadonlyArray<{
      readonly at: string;
      readonly changes: ReadonlyArray<{
        readonly confirmable: boolean;
        readonly conflict: boolean;
        readonly current: string | null | undefined;
        readonly currentBy: {
          readonly agent: string | null | undefined;
          readonly at: string;
          readonly session: string | null | undefined;
        } | null | undefined;
        readonly entity: string;
        readonly entityId: number;
        readonly field: string;
        readonly kind: UndoChangeKind;
        readonly owner: string | null | undefined;
        readonly reason: string | null | undefined;
        readonly result: string | null | undefined;
        readonly taskDisplayId: string;
        readonly text: string | null | undefined;
      }>;
      readonly tasks: ReadonlyArray<{
        readonly displayId: string;
        readonly revision: number;
        readonly taskId: string;
      }>;
      readonly writeId: number;
    }>;
  };
};
export type useUndoPreviewQuery = {
  response: useUndoPreviewQuery$data;
  variables: useUndoPreviewQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "direction"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "steps"
  }
],
v1 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "at",
  "storageKey": null
},
v2 = [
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
        "name": "steps",
        "variableName": "steps"
      }
    ],
    "concreteType": "UndoPreview",
    "kind": "LinkedField",
    "name": "undoPreview",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "more",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "capReached",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "UndoStep",
        "kind": "LinkedField",
        "name": "steps",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "writeId",
            "storageKey": null
          },
          (v1/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "UndoTask",
            "kind": "LinkedField",
            "name": "tasks",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "taskId",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "displayId",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "revision",
                "storageKey": null
              }
            ],
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "UndoChange",
            "kind": "LinkedField",
            "name": "changes",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "entity",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "entityId",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "taskDisplayId",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "kind",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "field",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "text",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "owner",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "current",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "result",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "conflict",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "confirmable",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "reason",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "concreteType": "Provenance",
                "kind": "LinkedField",
                "name": "currentBy",
                "plural": false,
                "selections": [
                  (v1/*:: as any*/),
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
                  }
                ],
                "storageKey": null
              }
            ],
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
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "useUndoPreviewQuery",
    "selections": (v2/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "useUndoPreviewQuery",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "02b0d22492dd384331824dae0a1d83af",
    "id": "bf10009d05a1922ca2c6cc08d7400c08e6c4529cf5068b357f0b45d245fa1d90",
    "metadata": {},
    "name": "useUndoPreviewQuery",
    "operationKind": "query",
    "text": "query useUndoPreviewQuery(\n  $direction: UndoDirection!\n  $steps: Int!\n) {\n  undoPreview(direction: $direction, steps: $steps) {\n    more\n    capReached\n    steps {\n      writeId\n      at\n      tasks {\n        taskId\n        displayId\n        revision\n      }\n      changes {\n        entity\n        entityId\n        taskDisplayId\n        kind\n        field\n        text\n        owner\n        current\n        result\n        conflict\n        confirmable\n        reason\n        currentBy {\n          at\n          agent\n          session\n        }\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "c46cddb111c927b7d58c26b2d05425e4";

export default node;

/**
 * @generated SignedSource<<79ca74d40f95ca0d6ab847a9d7cd0811>>
 * @relayHash 2694f831dd09a66be068e69f517eedd2
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID c04006df4e0cc883f83322f682e67436605e4df958020daac482da26be24bffe

import { ConcreteRequest } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type CreateTaskInput = {
  acceptance?: string | null | undefined;
  description?: string | null | undefined;
  labels?: ReadonlyArray<string> | null | undefined;
  priority?: Priority | null | undefined;
  project: string;
  size?: TaskSize | null | undefined;
  title: string;
  type?: string | null | undefined;
};
export type NewTaskDialogMutation$variables = {
  input: CreateTaskInput;
  key: string;
};
export type NewTaskDialogMutation$data = {
  readonly createTask: {
    readonly displayId: string;
    readonly id: string;
  };
};
export type NewTaskDialogMutation = {
  response: NewTaskDialogMutation$data;
  variables: NewTaskDialogMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "input"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "key"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "input",
        "variableName": "input"
      },
      {
        "kind": "Variable",
        "name": "key",
        "variableName": "key"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "createTask",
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
        "name": "displayId",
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
    "name": "NewTaskDialogMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "NewTaskDialogMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "2694f831dd09a66be068e69f517eedd2",
    "id": "c04006df4e0cc883f83322f682e67436605e4df958020daac482da26be24bffe",
    "metadata": {},
    "name": "NewTaskDialogMutation",
    "operationKind": "mutation",
    "text": "mutation NewTaskDialogMutation(\n  $input: CreateTaskInput!\n  $key: String!\n) {\n  createTask(input: $input, key: $key) {\n    id\n    displayId\n  }\n}\n"
  }
};
})();

(node as any).hash = "75cd7f7710f442008fc8d49466cde5a3";

export default node;

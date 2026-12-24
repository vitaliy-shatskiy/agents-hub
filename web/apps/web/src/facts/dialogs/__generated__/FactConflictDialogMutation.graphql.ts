/**
 * @generated SignedSource<<582c79dfc34b7b7473fffb6fadf494d8>>
 * @relayHash 44cad390a349a6937d6a74efacff02a5
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 21877df0546ce8a75c610a42be742a4a0b6c126b8f6982ad8353e48aae058457

import { ConcreteRequest } from 'relay-runtime';
export type ConflictKeep = "DATABASE" | "FILE" | "RETIRE_AGAIN" | "%future added value";
export type FactConflictDialogMutation$variables = {
  id: string;
  keep: ConflictKeep;
  revision: number;
};
export type FactConflictDialogMutation$data = {
  readonly resolveConflict: {
    readonly fact: {
      readonly id: string;
      readonly revision: number;
    } | null | undefined;
    readonly notWritten: ReadonlyArray<string>;
  };
};
export type FactConflictDialogMutation = {
  response: FactConflictDialogMutation$data;
  variables: FactConflictDialogMutation$variables;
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
    "name": "keep"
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
        "name": "keep",
        "variableName": "keep"
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      }
    ],
    "concreteType": "ConflictResolution",
    "kind": "LinkedField",
    "name": "resolveConflict",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "notWritten",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "Fact",
        "kind": "LinkedField",
        "name": "fact",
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
    "name": "FactConflictDialogMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "FactConflictDialogMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "44cad390a349a6937d6a74efacff02a5",
    "id": "21877df0546ce8a75c610a42be742a4a0b6c126b8f6982ad8353e48aae058457",
    "metadata": {},
    "name": "FactConflictDialogMutation",
    "operationKind": "mutation",
    "text": "mutation FactConflictDialogMutation(\n  $id: ID!\n  $keep: ConflictKeep!\n  $revision: Long!\n) {\n  resolveConflict(id: $id, keep: $keep, revision: $revision) {\n    notWritten\n    fact {\n      id\n      revision\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "9135b12a8858cf75c78d4c3070deb739";

export default node;

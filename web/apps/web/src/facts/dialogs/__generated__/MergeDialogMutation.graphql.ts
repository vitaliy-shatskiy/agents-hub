/**
 * @generated SignedSource<<43b0246ee74a2200919cfa3e76869a8e>>
 * @relayHash 94a0bf0033b2f7a0c85785bd5815b638
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 0314d04d2306a02bf6cbb7bb7f45e06ae03c9351bc6229762c5aa0381639ff81

import { ConcreteRequest } from 'relay-runtime';
export type MergeDialogMutation$variables = {
  a: string;
  b: string;
  grant: string;
};
export type MergeDialogMutation$data = {
  readonly mergeFacts: {
    readonly displayId: string;
    readonly id: string;
  };
};
export type MergeDialogMutation = {
  response: MergeDialogMutation$data;
  variables: MergeDialogMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "a"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "b"
  },
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "grant"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "a",
        "variableName": "a"
      },
      {
        "kind": "Variable",
        "name": "b",
        "variableName": "b"
      },
      {
        "kind": "Variable",
        "name": "grant",
        "variableName": "grant"
      }
    ],
    "concreteType": "Fact",
    "kind": "LinkedField",
    "name": "mergeFacts",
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
    "name": "MergeDialogMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "MergeDialogMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "94a0bf0033b2f7a0c85785bd5815b638",
    "id": "0314d04d2306a02bf6cbb7bb7f45e06ae03c9351bc6229762c5aa0381639ff81",
    "metadata": {},
    "name": "MergeDialogMutation",
    "operationKind": "mutation",
    "text": "mutation MergeDialogMutation(\n  $a: ID!\n  $b: ID!\n  $grant: String!\n) {\n  mergeFacts(a: $a, b: $b, grant: $grant) {\n    id\n    displayId\n  }\n}\n"
  }
};
})();

(node as any).hash = "a4282a92a2195b40637d9152adf91a04";

export default node;

/**
 * @generated SignedSource<<6538cb1090b7232acec558c1568b84c6>>
 * @relayHash 592394f6243b28b59c836c0a6dba9510
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 11a7ede88745db8f0e99d3d0d77382c0a8e4de24f6d16b68b08b388c6ac97e7d

import { ConcreteRequest } from 'relay-runtime';
export type MemoryCardTabReviewedMutation$variables = {
  id: string;
  revision: number;
};
export type MemoryCardTabReviewedMutation$data = {
  readonly resolveConflict: {
    readonly fact: {
      readonly id: string;
    } | null | undefined;
    readonly notWritten: ReadonlyArray<string>;
  };
};
export type MemoryCardTabReviewedMutation = {
  response: MemoryCardTabReviewedMutation$data;
  variables: MemoryCardTabReviewedMutation$variables;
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
        "kind": "Literal",
        "name": "keep",
        "value": "FILE"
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
    "name": "MemoryCardTabReviewedMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "MemoryCardTabReviewedMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "592394f6243b28b59c836c0a6dba9510",
    "id": "11a7ede88745db8f0e99d3d0d77382c0a8e4de24f6d16b68b08b388c6ac97e7d",
    "metadata": {},
    "name": "MemoryCardTabReviewedMutation",
    "operationKind": "mutation",
    "text": "mutation MemoryCardTabReviewedMutation(\n  $id: ID!\n  $revision: Long!\n) {\n  resolveConflict(id: $id, keep: FILE, revision: $revision) {\n    notWritten\n    fact {\n      id\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "bf34de8aecbdeab20d300b536d82eeeb";

export default node;

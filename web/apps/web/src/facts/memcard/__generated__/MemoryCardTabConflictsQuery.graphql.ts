/**
 * @generated SignedSource<<16d0e74f5c92b0ead1313dca6228e191>>
 * @relayHash 5508f34a227354a27fd4aadce46942d4
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 3919acb431511cf49547b03e60a6fdc73d38083e27125b568004b710145a031b

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type MemoryCardTabConflictsQuery$variables = {
  scope: FactScopeInput;
};
export type MemoryCardTabConflictsQuery$data = {
  readonly memoryConflicts: ReadonlyArray<{
    readonly card: {
      readonly id: string;
    };
    readonly id: string;
    readonly kind: string;
    readonly notice: string;
    readonly revision: number;
  }>;
};
export type MemoryCardTabConflictsQuery = {
  response: MemoryCardTabConflictsQuery$data;
  variables: MemoryCardTabConflictsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "scope"
  }
],
v1 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "FactConflict",
    "kind": "LinkedField",
    "name": "memoryConflicts",
    "plural": true,
    "selections": [
      (v1/*:: as any*/),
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
        "name": "notice",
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
        "concreteType": "MemoryCard",
        "kind": "LinkedField",
        "name": "card",
        "plural": false,
        "selections": [
          (v1/*:: as any*/)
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
    "name": "MemoryCardTabConflictsQuery",
    "selections": (v2/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "MemoryCardTabConflictsQuery",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "5508f34a227354a27fd4aadce46942d4",
    "id": "3919acb431511cf49547b03e60a6fdc73d38083e27125b568004b710145a031b",
    "metadata": {},
    "name": "MemoryCardTabConflictsQuery",
    "operationKind": "query",
    "text": "query MemoryCardTabConflictsQuery(\n  $scope: FactScopeInput!\n) {\n  memoryConflicts(scope: $scope) {\n    id\n    kind\n    notice\n    revision\n    card {\n      id\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "fd43373e1d7fd3dd89e6111f7dc7c17d";

export default node;

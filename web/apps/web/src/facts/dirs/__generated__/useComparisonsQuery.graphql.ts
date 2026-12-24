/**
 * @generated SignedSource<<218e602991a32904199899319984b929>>
 * @relayHash 95b5f96aca4269b3fead58bc3c8b4737
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 2ad0a75bc4a4cd9e163835949d081c02b581be193be28418e15bbd9c11fe5144

import { ConcreteRequest } from 'relay-runtime';
export type useComparisonsQuery$variables = {
  id: string;
};
export type useComparisonsQuery$data = {
  readonly directoryComparison: {
    readonly differing: number;
    readonly firstDifferingCard: {
      readonly id: string;
    } | null | undefined;
    readonly identical: boolean;
  };
};
export type useComparisonsQuery = {
  response: useComparisonsQuery$data;
  variables: useComparisonsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "id"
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
      }
    ],
    "concreteType": "DirectoryComparison",
    "kind": "LinkedField",
    "name": "directoryComparison",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "identical",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "differing",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "MemoryCard",
        "kind": "LinkedField",
        "name": "firstDifferingCard",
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
    "name": "useComparisonsQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "useComparisonsQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "95b5f96aca4269b3fead58bc3c8b4737",
    "id": "2ad0a75bc4a4cd9e163835949d081c02b581be193be28418e15bbd9c11fe5144",
    "metadata": {},
    "name": "useComparisonsQuery",
    "operationKind": "query",
    "text": "query useComparisonsQuery(\n  $id: ID!\n) {\n  directoryComparison(id: $id) {\n    identical\n    differing\n    firstDifferingCard {\n      id\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "7e35b7a833581a1e30b22f5eeba30578";

export default node;

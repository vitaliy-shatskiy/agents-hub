/**
 * @generated SignedSource<<4b1752e0104073386fadbc2389c2bc2a>>
 * @relayHash 4d9f3953d159b3238aeca3e879dc0678
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 1dbb2d09988c8d5761e34d9847cb406235d70cf5738d3982725f0d6101728751

import { ConcreteRequest } from 'relay-runtime';
export type ShellDataHeadQuery$variables = Record<PropertyKey, never>;
export type ShellDataHeadQuery$data = {
  readonly hubStatus: {
    readonly lastSeq: number;
  };
};
export type ShellDataHeadQuery = {
  response: ShellDataHeadQuery$data;
  variables: ShellDataHeadQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "alias": null,
    "args": null,
    "concreteType": "HubStatus",
    "kind": "LinkedField",
    "name": "hubStatus",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "lastSeq",
        "storageKey": null
      }
    ],
    "storageKey": null
  }
];
return {
  "fragment": {
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "ShellDataHeadQuery",
    "selections": (v0/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "ShellDataHeadQuery",
    "selections": (v0/*:: as any*/)
  },
  "params": {
    "cacheID": "4d9f3953d159b3238aeca3e879dc0678",
    "id": "1dbb2d09988c8d5761e34d9847cb406235d70cf5738d3982725f0d6101728751",
    "metadata": {},
    "name": "ShellDataHeadQuery",
    "operationKind": "query",
    "text": "query ShellDataHeadQuery {\n  hubStatus {\n    lastSeq\n  }\n}\n"
  }
};
})();

(node as any).hash = "2292e07b9046b63d349e63d43563b485";

export default node;

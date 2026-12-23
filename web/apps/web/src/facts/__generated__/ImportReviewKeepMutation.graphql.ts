/**
 * @generated SignedSource<<476b683f169c345ec04fee6f04d58378>>
 * @relayHash 21789074ade399e2bb21b8c80e1b7850
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID f39bf506353ad560bdb46efa3fa9d49827f0d284f16fd48982cfd555867d928d

import { ConcreteRequest } from 'relay-runtime';
export type ImportReviewKeepMutation$variables = {
  a: string;
  b: string;
};
export type ImportReviewKeepMutation$data = {
  readonly keepSimilarPair: boolean;
};
export type ImportReviewKeepMutation = {
  response: ImportReviewKeepMutation$data;
  variables: ImportReviewKeepMutation$variables;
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
      }
    ],
    "kind": "ScalarField",
    "name": "keepSimilarPair",
    "storageKey": null
  }
];
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "ImportReviewKeepMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "ImportReviewKeepMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "21789074ade399e2bb21b8c80e1b7850",
    "id": "f39bf506353ad560bdb46efa3fa9d49827f0d284f16fd48982cfd555867d928d",
    "metadata": {},
    "name": "ImportReviewKeepMutation",
    "operationKind": "mutation",
    "text": "mutation ImportReviewKeepMutation(\n  $a: ID!\n  $b: ID!\n) {\n  keepSimilarPair(a: $a, b: $b)\n}\n"
  }
};
})();

(node as any).hash = "173d53dcb3a8455bb637f9e1a7a3411c";

export default node;

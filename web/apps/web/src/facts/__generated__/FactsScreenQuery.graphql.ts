/**
 * @generated SignedSource<<510e8de53d7da03482804d363061a8d4>>
 * @relayHash e395d546c5f793ddb6b5e80520f353f8
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID f9a36db43d5bb6d83e18dfa85bf70857ad52ac8f5a63b6209a491883ca1784cb

import { ConcreteRequest } from 'relay-runtime';
export type FactsScreenQuery$variables = Record<PropertyKey, never>;
export type FactsScreenQuery$data = {
  readonly memoryEnabled: boolean;
};
export type FactsScreenQuery = {
  response: FactsScreenQuery$data;
  variables: FactsScreenQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "memoryEnabled",
    "storageKey": null
  }
];
return {
  "fragment": {
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "FactsScreenQuery",
    "selections": (v0/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "FactsScreenQuery",
    "selections": (v0/*:: as any*/)
  },
  "params": {
    "cacheID": "e395d546c5f793ddb6b5e80520f353f8",
    "id": "f9a36db43d5bb6d83e18dfa85bf70857ad52ac8f5a63b6209a491883ca1784cb",
    "metadata": {},
    "name": "FactsScreenQuery",
    "operationKind": "query",
    "text": "query FactsScreenQuery {\n  memoryEnabled\n}\n"
  }
};
})();

(node as any).hash = "039f4b4bcfe98026b2e09b521ced29a4";

export default node;

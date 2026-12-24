/**
 * @generated SignedSource<<ee64ab7b1743bf1a057706992a28a09d>>
 * @relayHash aaef2e3bb2090f208f6ade9de797ad76
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 0bbc918b8e87a9561e39583c59a1797082eaf0a86ecc2e298ba13130dfe08d4b

import { ConcreteRequest } from 'relay-runtime';
export type switchRunStepsSubscription$variables = {
  id: string;
};
export type switchRunStepsSubscription$data = {
  readonly directorySwitch: {
    readonly done: boolean;
    readonly error: string | null | undefined;
    readonly name: string;
    readonly of: number;
    readonly step: number;
  };
};
export type switchRunStepsSubscription = {
  response: switchRunStepsSubscription$data;
  variables: switchRunStepsSubscription$variables;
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
    "concreteType": "SwitchStep",
    "kind": "LinkedField",
    "name": "directorySwitch",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "step",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "of",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "name",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "done",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "error",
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
    "name": "switchRunStepsSubscription",
    "selections": (v1/*:: as any*/),
    "type": "Subscription",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "switchRunStepsSubscription",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "aaef2e3bb2090f208f6ade9de797ad76",
    "id": "0bbc918b8e87a9561e39583c59a1797082eaf0a86ecc2e298ba13130dfe08d4b",
    "metadata": {},
    "name": "switchRunStepsSubscription",
    "operationKind": "subscription",
    "text": "subscription switchRunStepsSubscription(\n  $id: ID!\n) {\n  directorySwitch(id: $id) {\n    step\n    of\n    name\n    done\n    error\n  }\n}\n"
  }
};
})();

(node as any).hash = "d6b611ac3ad633046d6c2fa981cfc8e2";

export default node;

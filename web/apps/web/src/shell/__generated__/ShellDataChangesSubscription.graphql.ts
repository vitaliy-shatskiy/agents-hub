/**
 * @generated SignedSource<<2a53231974f482568448f019321332f6>>
 * @relayHash 94d6959e43d5a227b6ea2e7f27c2246e
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 51447723bbe9b9878f627e3a60504bf28ff6fe91428b4c850c66a7972acbe09c

import { ConcreteRequest } from 'relay-runtime';
export type ShellDataChangesSubscription$variables = {
  afterSeq: number;
};
export type ShellDataChangesSubscription$data = {
  readonly changes: {
    readonly agent: string | null | undefined;
    readonly at: string | null | undefined;
    readonly entity: string | null | undefined;
    readonly entityId: number | null | undefined;
    readonly op: string | null | undefined;
    readonly seq: number;
    readonly session: string | null | undefined;
    readonly truncated: boolean;
  };
};
export type ShellDataChangesSubscription = {
  response: ShellDataChangesSubscription$data;
  variables: ShellDataChangesSubscription$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "afterSeq"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "afterSeq",
        "variableName": "afterSeq"
      }
    ],
    "concreteType": "ChangeEvent",
    "kind": "LinkedField",
    "name": "changes",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "seq",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "truncated",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "entity",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "entityId",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "op",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "at",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "agent",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "session",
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
    "name": "ShellDataChangesSubscription",
    "selections": (v1/*:: as any*/),
    "type": "Subscription",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "ShellDataChangesSubscription",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "94d6959e43d5a227b6ea2e7f27c2246e",
    "id": "51447723bbe9b9878f627e3a60504bf28ff6fe91428b4c850c66a7972acbe09c",
    "metadata": {},
    "name": "ShellDataChangesSubscription",
    "operationKind": "subscription",
    "text": "subscription ShellDataChangesSubscription(\n  $afterSeq: Long!\n) {\n  changes(afterSeq: $afterSeq) {\n    seq\n    truncated\n    entity\n    entityId\n    op\n    at\n    agent\n    session\n  }\n}\n"
  }
};
})();

(node as any).hash = "9be82a9102dfd292ae61990f46b3bdbd";

export default node;

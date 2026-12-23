/**
 * @generated SignedSource<<14fa7bf5200368493d923feaee3abaaa>>
 * @relayHash c978362fcf38745d26df2fc01bc3bef2
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID b626ae4457239589eb53887eb84c0dce80612374e3357a3a03c00ae26b9d6ed9

import { ConcreteRequest } from 'relay-runtime';
export type ProvenanceStripQuery$variables = {
  code: string;
};
export type ProvenanceStripQuery$data = {
  readonly task: {
    readonly rowId: number;
    readonly stats: {
      readonly agentTokens: number;
      readonly created: {
        readonly account: string | null | undefined;
        readonly agent: string | null | undefined;
        readonly at: string;
        readonly model: string | null | undefined;
        readonly session: string | null | undefined;
      };
      readonly lastChange: {
        readonly account: string | null | undefined;
        readonly agent: string | null | undefined;
        readonly at: string;
        readonly model: string | null | undefined;
        readonly session: string | null | undefined;
      };
      readonly versions: number;
    };
  } | null | undefined;
};
export type ProvenanceStripQuery = {
  response: ProvenanceStripQuery$data;
  variables: ProvenanceStripQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "code"
  }
],
v1 = [
  {
    "kind": "Variable",
    "name": "displayId",
    "variableName": "code"
  }
],
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v3 = [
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
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "account",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "model",
    "storageKey": null
  }
],
v4 = {
  "alias": null,
  "args": null,
  "concreteType": "TaskStats",
  "kind": "LinkedField",
  "name": "stats",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "concreteType": "Provenance",
      "kind": "LinkedField",
      "name": "created",
      "plural": false,
      "selections": (v3/*:: as any*/),
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "concreteType": "Provenance",
      "kind": "LinkedField",
      "name": "lastChange",
      "plural": false,
      "selections": (v3/*:: as any*/),
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "versions",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "agentTokens",
      "storageKey": null
    }
  ],
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "ProvenanceStripQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "task",
        "plural": false,
        "selections": [
          (v2/*:: as any*/),
          (v4/*:: as any*/)
        ],
        "storageKey": null
      }
    ],
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "ProvenanceStripQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "task",
        "plural": false,
        "selections": [
          (v2/*:: as any*/),
          (v4/*:: as any*/),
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
    ]
  },
  "params": {
    "cacheID": "c978362fcf38745d26df2fc01bc3bef2",
    "id": "b626ae4457239589eb53887eb84c0dce80612374e3357a3a03c00ae26b9d6ed9",
    "metadata": {},
    "name": "ProvenanceStripQuery",
    "operationKind": "query",
    "text": "query ProvenanceStripQuery(\n  $code: String!\n) {\n  task(displayId: $code) {\n    rowId\n    stats {\n      created {\n        at\n        agent\n        session\n        account\n        model\n      }\n      lastChange {\n        at\n        agent\n        session\n        account\n        model\n      }\n      versions\n      agentTokens\n    }\n    id\n  }\n}\n"
  }
};
})();

(node as any).hash = "f5eab622a0a8d15a73f49938652688a2";

export default node;

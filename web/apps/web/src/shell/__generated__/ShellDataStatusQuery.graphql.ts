/**
 * @generated SignedSource<<669405175b522d5fa14dac7c9e95b03d>>
 * @relayHash d5a52cac45658b5f8870f76031621545
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 81df45532502d1497992f3892334589c46576e289fe07c0dc42ae7f5f853083b

import { ConcreteRequest } from 'relay-runtime';
export type ShellDataStatusQuery$variables = Record<PropertyKey, never>;
export type ShellDataStatusQuery$data = {
  readonly hubStatus: {
    readonly backup: {
      readonly error: string | null | undefined;
      readonly lastVerifiedAt: string | null | undefined;
      readonly ok: boolean;
    };
    readonly eco: {
      readonly since: string | null | undefined;
      readonly until: string | null | undefined;
    } | null | undefined;
    readonly queue: {
      readonly rejected: number;
      readonly waiting: number;
    };
    readonly version: string;
    readonly workers: ReadonlyArray<{
      readonly awake: boolean;
      readonly name: string;
    }>;
  };
};
export type ShellDataStatusQuery = {
  response: ShellDataStatusQuery$data;
  variables: ShellDataStatusQuery$variables;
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
        "name": "version",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "BackupState",
        "kind": "LinkedField",
        "name": "backup",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "lastVerifiedAt",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "ok",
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
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "QueueState",
        "kind": "LinkedField",
        "name": "queue",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "waiting",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "rejected",
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "WorkerState",
        "kind": "LinkedField",
        "name": "workers",
        "plural": true,
        "selections": [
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
            "name": "awake",
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "EcoInfo",
        "kind": "LinkedField",
        "name": "eco",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "until",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "since",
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
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "ShellDataStatusQuery",
    "selections": (v0/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "ShellDataStatusQuery",
    "selections": (v0/*:: as any*/)
  },
  "params": {
    "cacheID": "d5a52cac45658b5f8870f76031621545",
    "id": "81df45532502d1497992f3892334589c46576e289fe07c0dc42ae7f5f853083b",
    "metadata": {},
    "name": "ShellDataStatusQuery",
    "operationKind": "query",
    "text": "query ShellDataStatusQuery {\n  hubStatus {\n    version\n    backup {\n      lastVerifiedAt\n      ok\n      error\n    }\n    queue {\n      waiting\n      rejected\n    }\n    workers {\n      name\n      awake\n    }\n    eco {\n      until\n      since\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "87c7a255aaecee265259d27fcea87724";

export default node;

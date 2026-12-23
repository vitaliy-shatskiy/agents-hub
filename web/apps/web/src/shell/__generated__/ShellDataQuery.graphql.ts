/**
 * @generated SignedSource<<2f06217d2f1f50c0c744d294632d4688>>
 * @relayHash 4d4c6a1f9e50d20397bb4c1009b80321
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 0d2e63c4da75b90673ca4f93f87a398410b0d97430f21e35ca87224baad15926

import { ConcreteRequest } from 'relay-runtime';
export type ShellDataQuery$variables = Record<PropertyKey, never>;
export type ShellDataQuery$data = {
  readonly agentUsageEnabled: boolean;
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
  readonly projects: {
    readonly edges: ReadonlyArray<{
      readonly node: {
        readonly id: string;
        readonly key: string;
        readonly name: string;
      };
    }>;
    readonly pageInfo: {
      readonly hasNextPage: boolean;
    };
  };
  readonly viewer: {
    readonly agent: string | null | undefined;
    readonly agentSession: string | null | undefined;
    readonly linkMadeAt: string | null | undefined;
    readonly linkMadeBy: string | null | undefined;
    readonly name: string;
    readonly readOnlyUntil: string | null | undefined;
  } | null | undefined;
};
export type ShellDataQuery = {
  response: ShellDataQuery$data;
  variables: ShellDataQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "name",
  "storageKey": null
},
v1 = [
  {
    "alias": null,
    "args": null,
    "concreteType": "Viewer",
    "kind": "LinkedField",
    "name": "viewer",
    "plural": false,
    "selections": [
      (v0/*:: as any*/),
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "readOnlyUntil",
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
        "name": "agentSession",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "linkMadeAt",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "linkMadeBy",
        "storageKey": null
      }
    ],
    "storageKey": null
  },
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
          (v0/*:: as any*/),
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
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "agentUsageEnabled",
    "storageKey": null
  },
  {
    "alias": null,
    "args": [
      {
        "kind": "Literal",
        "name": "first",
        "value": 50
      }
    ],
    "concreteType": "ProjectConnection",
    "kind": "LinkedField",
    "name": "projects",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "ProjectEdge",
        "kind": "LinkedField",
        "name": "edges",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "Project",
            "kind": "LinkedField",
            "name": "node",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "id",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "key",
                "storageKey": null
              },
              (v0/*:: as any*/)
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "PageInfo",
        "kind": "LinkedField",
        "name": "pageInfo",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "hasNextPage",
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ],
    "storageKey": "projects(first:50)"
  }
];
return {
  "fragment": {
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "ShellDataQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "ShellDataQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "4d4c6a1f9e50d20397bb4c1009b80321",
    "id": "0d2e63c4da75b90673ca4f93f87a398410b0d97430f21e35ca87224baad15926",
    "metadata": {},
    "name": "ShellDataQuery",
    "operationKind": "query",
    "text": "query ShellDataQuery {\n  viewer {\n    name\n    readOnlyUntil\n    agent\n    agentSession\n    linkMadeAt\n    linkMadeBy\n  }\n  hubStatus {\n    version\n    backup {\n      lastVerifiedAt\n      ok\n      error\n    }\n    queue {\n      waiting\n      rejected\n    }\n    workers {\n      name\n      awake\n    }\n    eco {\n      until\n      since\n    }\n  }\n  agentUsageEnabled\n  projects(first: 50) {\n    edges {\n      node {\n        id\n        key\n        name\n      }\n    }\n    pageInfo {\n      hasNextPage\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "7c60aa8ce7c3efbba4c7b2ada5a7d3c5";

export default node;

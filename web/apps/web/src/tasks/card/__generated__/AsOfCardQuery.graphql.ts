/**
 * @generated SignedSource<<309187872c3e0c4832f6dbf9faac95c8>>
 * @relayHash 0be69516e8b1645ce9ecc271b3568219
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID eb32ef187fc6998f8eabfed1d41c6037b88c787fdffa3463c58607b8fb71755a

import { ConcreteRequest } from 'relay-runtime';
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type AsOfCardQuery$variables = {
  at: string;
  code: string;
};
export type AsOfCardQuery$data = {
  readonly task: {
    readonly acceptance: string | null | undefined;
    readonly asOf: {
      readonly acceptance: string | null | undefined;
      readonly at: string;
      readonly deferUntil: string | null | undefined;
      readonly description: string | null | undefined;
      readonly design: string | null | undefined;
      readonly dueAt: string | null | undefined;
      readonly hours: number | null | undefined;
      readonly labels: ReadonlyArray<string>;
      readonly links: ReadonlyArray<{
        readonly linkId: number;
        readonly otherDisplayId: string;
        readonly otherStatus: TaskStatus | null | undefined;
        readonly otherTitle: string | null | undefined;
        readonly outgoing: boolean;
        readonly readiness: boolean;
        readonly type: string;
      }>;
      readonly priority: Priority;
      readonly revision: number;
      readonly seq: number;
      readonly size: TaskSize | null | undefined;
      readonly status: TaskStatus;
      readonly title: string;
      readonly type: string;
    } | null | undefined;
    readonly createdAt: string;
    readonly deferUntil: string | null | undefined;
    readonly description: string | null | undefined;
    readonly design: string | null | undefined;
    readonly displayId: string;
    readonly dueAt: string | null | undefined;
    readonly hours: number | null | undefined;
    readonly id: string;
    readonly labels: ReadonlyArray<string>;
    readonly links: {
      readonly items: ReadonlyArray<{
        readonly linkId: number;
        readonly other: {
          readonly status: TaskStatus;
        } | null | undefined;
      }>;
    };
    readonly priority: Priority;
    readonly project: {
      readonly colourSlot: number | null | undefined;
      readonly confirmed: boolean;
      readonly id: string;
      readonly key: string;
      readonly name: string;
      readonly work: boolean;
    };
    readonly rowId: number;
    readonly size: TaskSize | null | undefined;
    readonly status: TaskStatus;
    readonly title: string;
    readonly type: string;
    readonly work: boolean;
  } | null | undefined;
};
export type AsOfCardQuery = {
  response: AsOfCardQuery$data;
  variables: AsOfCardQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "at"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "code"
},
v2 = [
  {
    "kind": "Variable",
    "name": "displayId",
    "variableName": "code"
  }
],
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "displayId",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "type",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "title",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "status",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "priority",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "size",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "hours",
  "storageKey": null
},
v12 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "description",
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "design",
  "storageKey": null
},
v14 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "acceptance",
  "storageKey": null
},
v15 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "deferUntil",
  "storageKey": null
},
v16 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "dueAt",
  "storageKey": null
},
v17 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "labels",
  "storageKey": null
},
v18 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "createdAt",
  "storageKey": null
},
v19 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v20 = {
  "alias": null,
  "args": null,
  "concreteType": "Project",
  "kind": "LinkedField",
  "name": "project",
  "plural": false,
  "selections": [
    (v3/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "key",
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
      "name": "colourSlot",
      "storageKey": null
    },
    (v19/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "confirmed",
      "storageKey": null
    }
  ],
  "storageKey": null
},
v21 = [
  {
    "kind": "Literal",
    "name": "first",
    "value": 100
  }
],
v22 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "linkId",
  "storageKey": null
},
v23 = {
  "alias": null,
  "args": [
    {
      "kind": "Variable",
      "name": "at",
      "variableName": "at"
    }
  ],
  "concreteType": "TaskVersion",
  "kind": "LinkedField",
  "name": "asOf",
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
      "name": "at",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "revision",
      "storageKey": null
    },
    (v7/*:: as any*/),
    (v6/*:: as any*/),
    (v8/*:: as any*/),
    (v9/*:: as any*/),
    (v10/*:: as any*/),
    (v11/*:: as any*/),
    (v12/*:: as any*/),
    (v13/*:: as any*/),
    (v14/*:: as any*/),
    (v15/*:: as any*/),
    (v16/*:: as any*/),
    (v17/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "concreteType": "TaskLinkVersion",
      "kind": "LinkedField",
      "name": "links",
      "plural": true,
      "selections": [
        (v22/*:: as any*/),
        (v6/*:: as any*/),
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "outgoing",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "readiness",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "otherDisplayId",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "otherTitle",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "otherStatus",
          "storageKey": null
        }
      ],
      "storageKey": null
    }
  ],
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "AsOfCardQuery",
    "selections": [
      {
        "alias": null,
        "args": (v2/*:: as any*/),
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "task",
        "plural": false,
        "selections": [
          (v3/*:: as any*/),
          (v4/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          (v8/*:: as any*/),
          (v9/*:: as any*/),
          (v10/*:: as any*/),
          (v11/*:: as any*/),
          (v12/*:: as any*/),
          (v13/*:: as any*/),
          (v14/*:: as any*/),
          (v15/*:: as any*/),
          (v16/*:: as any*/),
          (v17/*:: as any*/),
          (v18/*:: as any*/),
          (v19/*:: as any*/),
          (v20/*:: as any*/),
          {
            "alias": null,
            "args": (v21/*:: as any*/),
            "concreteType": "TaskLinks",
            "kind": "LinkedField",
            "name": "links",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "TaskLink",
                "kind": "LinkedField",
                "name": "items",
                "plural": true,
                "selections": [
                  (v22/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "concreteType": "Task",
                    "kind": "LinkedField",
                    "name": "other",
                    "plural": false,
                    "selections": [
                      (v8/*:: as any*/)
                    ],
                    "storageKey": null
                  }
                ],
                "storageKey": null
              }
            ],
            "storageKey": "links(first:100)"
          },
          (v23/*:: as any*/)
        ],
        "storageKey": null
      }
    ],
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v1/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "AsOfCardQuery",
    "selections": [
      {
        "alias": null,
        "args": (v2/*:: as any*/),
        "concreteType": "Task",
        "kind": "LinkedField",
        "name": "task",
        "plural": false,
        "selections": [
          (v3/*:: as any*/),
          (v4/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          (v8/*:: as any*/),
          (v9/*:: as any*/),
          (v10/*:: as any*/),
          (v11/*:: as any*/),
          (v12/*:: as any*/),
          (v13/*:: as any*/),
          (v14/*:: as any*/),
          (v15/*:: as any*/),
          (v16/*:: as any*/),
          (v17/*:: as any*/),
          (v18/*:: as any*/),
          (v19/*:: as any*/),
          (v20/*:: as any*/),
          {
            "alias": null,
            "args": (v21/*:: as any*/),
            "concreteType": "TaskLinks",
            "kind": "LinkedField",
            "name": "links",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "TaskLink",
                "kind": "LinkedField",
                "name": "items",
                "plural": true,
                "selections": [
                  (v22/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "concreteType": "Task",
                    "kind": "LinkedField",
                    "name": "other",
                    "plural": false,
                    "selections": [
                      (v8/*:: as any*/),
                      (v3/*:: as any*/)
                    ],
                    "storageKey": null
                  }
                ],
                "storageKey": null
              }
            ],
            "storageKey": "links(first:100)"
          },
          (v23/*:: as any*/)
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "0be69516e8b1645ce9ecc271b3568219",
    "id": "eb32ef187fc6998f8eabfed1d41c6037b88c787fdffa3463c58607b8fb71755a",
    "metadata": {},
    "name": "AsOfCardQuery",
    "operationKind": "query",
    "text": "query AsOfCardQuery(\n  $code: String!\n  $at: DateTime!\n) {\n  task(displayId: $code) {\n    id\n    rowId\n    displayId\n    type\n    title\n    status\n    priority\n    size\n    hours\n    description\n    design\n    acceptance\n    deferUntil\n    dueAt\n    labels\n    createdAt\n    work\n    project {\n      id\n      key\n      name\n      colourSlot\n      work\n      confirmed\n    }\n    links(first: 100) {\n      items {\n        linkId\n        other {\n          status\n          id\n        }\n      }\n    }\n    asOf(at: $at) {\n      seq\n      at\n      revision\n      title\n      type\n      status\n      priority\n      size\n      hours\n      description\n      design\n      acceptance\n      deferUntil\n      dueAt\n      labels\n      links {\n        linkId\n        type\n        outgoing\n        readiness\n        otherDisplayId\n        otherTitle\n        otherStatus\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "3f2d964506c3091bc5c25391a8198a5a";

export default node;

/**
 * @generated SignedSource<<17014c393934f67bb8c715be69bdbb4e>>
 * @relayHash cdbd15462ffd380567b8457a0cc1e1ee
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID bc434782923b8c3145b242050d3f6ba2f752816c63aac23f59724a460622b5ae

import { ConcreteRequest } from 'relay-runtime';
import { FragmentRefs } from "relay-runtime";
export type AuthorKind = "AGENT" | "OWNER" | "%future added value";
export type OrgScope = "ALL" | "PERSONAL" | "WORK" | "%future added value";
export type Priority = "P0" | "P1" | "P2" | "P3" | "P4" | "%future added value";
export type TaskSize = "L" | "M" | "S" | "XS" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type TaskFilterInput = {
  blockedOnly?: boolean;
  changedBy?: AuthorKind | null | undefined;
  changedBySession?: string | null | undefined;
  changedSince?: string | null | undefined;
  labels?: ReadonlyArray<string> | null | undefined;
  org?: OrgScope;
  priorities?: ReadonlyArray<Priority> | null | undefined;
  projects?: ReadonlyArray<string> | null | undefined;
  readyOnly?: boolean;
  sizes?: ReadonlyArray<TaskSize> | null | undefined;
  statuses?: ReadonlyArray<TaskStatus> | null | undefined;
  text?: string | null | undefined;
  types?: ReadonlyArray<string> | null | undefined;
};
export type LiveTasksQuery$variables = {
  afterSeq: number;
  filter: TaskFilterInput;
  org: OrgScope;
  projects?: ReadonlyArray<string> | null | undefined;
  untilSeq: number;
};
export type LiveTasksQuery$data = {
  readonly changedTasks: {
    readonly tasks: ReadonlyArray<{
      readonly matches: boolean;
      readonly task: {
        readonly createdAt: string;
        readonly deferUntil: string | null | undefined;
        readonly displayId: string;
        readonly dueAt: string | null | undefined;
        readonly hours: number | null | undefined;
        readonly id: string;
        readonly isBlocked: boolean;
        readonly labels: ReadonlyArray<string>;
        readonly priority: Priority;
        readonly project: {
          readonly colourSlot: number | null | undefined;
          readonly confirmed: boolean;
          readonly id: string;
          readonly key: string;
          readonly name: string;
          readonly work: boolean;
        };
        readonly revision: number;
        readonly rowId: number;
        readonly size: TaskSize | null | undefined;
        readonly stats: {
          readonly lastChange: {
            readonly agent: string | null | undefined;
            readonly at: string;
            readonly session: string | null | undefined;
          };
        };
        readonly status: TaskStatus;
        readonly storedStatus: TaskStatus;
        readonly title: string;
        readonly type: string;
        readonly updatedAt: string;
        readonly waitingForOwner: boolean;
        readonly work: boolean;
        readonly " $fragmentSpreads": FragmentRefs<"TaskBoardCard" | "TaskList_row">;
      };
    }>;
    readonly truncated: boolean;
    readonly untilSeq: number;
  };
  readonly taskCounts: {
    readonly byBoardColumn: ReadonlyArray<{
      readonly count: number;
      readonly status: TaskStatus;
    }>;
    readonly byStatus: ReadonlyArray<{
      readonly count: number;
      readonly status: TaskStatus;
    }>;
    readonly total: number;
  };
  readonly viewCounts: ReadonlyArray<{
    readonly count: number;
    readonly view: string;
  }>;
  readonly waitingForMe: {
    readonly totalCount: number;
  };
};
export type LiveTasksQuery = {
  response: LiveTasksQuery$data;
  variables: LiveTasksQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "afterSeq"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "filter"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "org"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "projects"
},
v4 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "untilSeq"
},
v5 = {
  "kind": "Variable",
  "name": "filter",
  "variableName": "filter"
},
v6 = [
  {
    "kind": "Variable",
    "name": "afterSeq",
    "variableName": "afterSeq"
  },
  (v5/*:: as any*/),
  {
    "kind": "Variable",
    "name": "untilSeq",
    "variableName": "untilSeq"
  }
],
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "untilSeq",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "truncated",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "matches",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "rowId",
  "storageKey": null
},
v12 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "displayId",
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "title",
  "storageKey": null
},
v14 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "status",
  "storageKey": null
},
v15 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "storedStatus",
  "storageKey": null
},
v16 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "isBlocked",
  "storageKey": null
},
v17 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "priority",
  "storageKey": null
},
v18 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "revision",
  "storageKey": null
},
v19 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "waitingForOwner",
  "storageKey": null
},
v20 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v21 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "blockedReason",
  "storageKey": null
},
v22 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "createdAt",
  "storageKey": null
},
v23 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "updatedAt",
  "storageKey": null
},
v24 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "key",
  "storageKey": null
},
v25 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "colourSlot",
  "storageKey": null
},
v26 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "confirmed",
  "storageKey": null
},
v27 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "type",
  "storageKey": null
},
v28 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "size",
  "storageKey": null
},
v29 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "hours",
  "storageKey": null
},
v30 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "labels",
  "storageKey": null
},
v31 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "deferUntil",
  "storageKey": null
},
v32 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "dueAt",
  "storageKey": null
},
v33 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "name",
  "storageKey": null
},
v34 = {
  "alias": null,
  "args": null,
  "concreteType": "Project",
  "kind": "LinkedField",
  "name": "project",
  "plural": false,
  "selections": [
    (v10/*:: as any*/),
    (v24/*:: as any*/),
    (v33/*:: as any*/),
    (v25/*:: as any*/),
    (v20/*:: as any*/),
    (v26/*:: as any*/)
  ],
  "storageKey": null
},
v35 = {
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
      "name": "lastChange",
      "plural": false,
      "selections": [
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
  ],
  "storageKey": null
},
v36 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "count",
  "storageKey": null
},
v37 = [
  (v14/*:: as any*/),
  (v36/*:: as any*/)
],
v38 = {
  "alias": null,
  "args": [
    (v5/*:: as any*/)
  ],
  "concreteType": "TaskCounts",
  "kind": "LinkedField",
  "name": "taskCounts",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "total",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "concreteType": "StatusCount",
      "kind": "LinkedField",
      "name": "byStatus",
      "plural": true,
      "selections": (v37/*:: as any*/),
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "concreteType": "StatusCount",
      "kind": "LinkedField",
      "name": "byBoardColumn",
      "plural": true,
      "selections": (v37/*:: as any*/),
      "storageKey": null
    }
  ],
  "storageKey": null
},
v39 = {
  "kind": "Variable",
  "name": "org",
  "variableName": "org"
},
v40 = {
  "kind": "Variable",
  "name": "projects",
  "variableName": "projects"
},
v41 = {
  "alias": null,
  "args": [
    (v39/*:: as any*/),
    (v40/*:: as any*/)
  ],
  "concreteType": "ViewCount",
  "kind": "LinkedField",
  "name": "viewCounts",
  "plural": true,
  "selections": [
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "view",
      "storageKey": null
    },
    (v36/*:: as any*/)
  ],
  "storageKey": null
},
v42 = {
  "alias": null,
  "args": [
    {
      "kind": "Literal",
      "name": "first",
      "value": 1
    },
    (v39/*:: as any*/),
    (v40/*:: as any*/)
  ],
  "concreteType": "WaitingConnection",
  "kind": "LinkedField",
  "name": "waitingForMe",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "totalCount",
      "storageKey": null
    }
  ],
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v3/*:: as any*/),
      (v4/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "LiveTasksQuery",
    "selections": [
      {
        "alias": null,
        "args": (v6/*:: as any*/),
        "concreteType": "ChangedTasks",
        "kind": "LinkedField",
        "name": "changedTasks",
        "plural": false,
        "selections": [
          (v7/*:: as any*/),
          (v8/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "ChangedTask",
            "kind": "LinkedField",
            "name": "tasks",
            "plural": true,
            "selections": [
              (v9/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Task",
                "kind": "LinkedField",
                "name": "task",
                "plural": false,
                "selections": [
                  {
                    "kind": "InlineDataFragmentSpread",
                    "name": "TaskBoardCard",
                    "selections": [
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
                      (v21/*:: as any*/),
                      (v22/*:: as any*/),
                      (v23/*:: as any*/),
                      {
                        "alias": null,
                        "args": null,
                        "concreteType": "Project",
                        "kind": "LinkedField",
                        "name": "project",
                        "plural": false,
                        "selections": [
                          (v24/*:: as any*/),
                          (v25/*:: as any*/),
                          (v26/*:: as any*/)
                        ],
                        "storageKey": null
                      }
                    ],
                    "args": null,
                    "argumentDefinitions": []
                  },
                  {
                    "kind": "InlineDataFragmentSpread",
                    "name": "TaskList_row",
                    "selections": [
                      (v10/*:: as any*/),
                      (v11/*:: as any*/),
                      (v12/*:: as any*/),
                      (v27/*:: as any*/),
                      (v13/*:: as any*/),
                      (v14/*:: as any*/),
                      (v15/*:: as any*/),
                      (v16/*:: as any*/),
                      (v21/*:: as any*/),
                      (v17/*:: as any*/),
                      (v28/*:: as any*/),
                      (v29/*:: as any*/),
                      (v30/*:: as any*/),
                      (v31/*:: as any*/),
                      (v32/*:: as any*/),
                      (v18/*:: as any*/),
                      (v20/*:: as any*/),
                      (v22/*:: as any*/),
                      (v23/*:: as any*/),
                      (v34/*:: as any*/),
                      (v35/*:: as any*/)
                    ],
                    "args": null,
                    "argumentDefinitions": []
                  },
                  (v10/*:: as any*/),
                  (v11/*:: as any*/),
                  (v12/*:: as any*/),
                  (v27/*:: as any*/),
                  (v13/*:: as any*/),
                  (v14/*:: as any*/),
                  (v15/*:: as any*/),
                  (v16/*:: as any*/),
                  (v17/*:: as any*/),
                  (v28/*:: as any*/),
                  (v29/*:: as any*/),
                  (v30/*:: as any*/),
                  (v19/*:: as any*/),
                  (v31/*:: as any*/),
                  (v32/*:: as any*/),
                  (v18/*:: as any*/),
                  (v20/*:: as any*/),
                  (v22/*:: as any*/),
                  (v23/*:: as any*/),
                  (v34/*:: as any*/),
                  (v35/*:: as any*/)
                ],
                "storageKey": null
              }
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      (v38/*:: as any*/),
      (v41/*:: as any*/),
      (v42/*:: as any*/)
    ],
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v4/*:: as any*/),
      (v1/*:: as any*/),
      (v3/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "LiveTasksQuery",
    "selections": [
      {
        "alias": null,
        "args": (v6/*:: as any*/),
        "concreteType": "ChangedTasks",
        "kind": "LinkedField",
        "name": "changedTasks",
        "plural": false,
        "selections": [
          (v7/*:: as any*/),
          (v8/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "ChangedTask",
            "kind": "LinkedField",
            "name": "tasks",
            "plural": true,
            "selections": [
              (v9/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Task",
                "kind": "LinkedField",
                "name": "task",
                "plural": false,
                "selections": [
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
                  (v21/*:: as any*/),
                  (v22/*:: as any*/),
                  (v23/*:: as any*/),
                  {
                    "alias": null,
                    "args": null,
                    "concreteType": "Project",
                    "kind": "LinkedField",
                    "name": "project",
                    "plural": false,
                    "selections": [
                      (v24/*:: as any*/),
                      (v25/*:: as any*/),
                      (v26/*:: as any*/),
                      (v10/*:: as any*/),
                      (v33/*:: as any*/),
                      (v20/*:: as any*/)
                    ],
                    "storageKey": null
                  },
                  (v27/*:: as any*/),
                  (v28/*:: as any*/),
                  (v29/*:: as any*/),
                  (v30/*:: as any*/),
                  (v31/*:: as any*/),
                  (v32/*:: as any*/),
                  (v35/*:: as any*/)
                ],
                "storageKey": null
              }
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      (v38/*:: as any*/),
      (v41/*:: as any*/),
      (v42/*:: as any*/)
    ]
  },
  "params": {
    "cacheID": "cdbd15462ffd380567b8457a0cc1e1ee",
    "id": "bc434782923b8c3145b242050d3f6ba2f752816c63aac23f59724a460622b5ae",
    "metadata": {},
    "name": "LiveTasksQuery",
    "operationKind": "query",
    "text": "query LiveTasksQuery(\n  $afterSeq: Long!\n  $untilSeq: Long!\n  $filter: TaskFilterInput!\n  $projects: [String!]\n  $org: OrgScope!\n) {\n  changedTasks(afterSeq: $afterSeq, untilSeq: $untilSeq, filter: $filter) {\n    untilSeq\n    truncated\n    tasks {\n      matches\n      task {\n        ...TaskBoardCard\n        ...TaskList_row\n        id\n        rowId\n        displayId\n        type\n        title\n        status\n        storedStatus\n        isBlocked\n        priority\n        size\n        hours\n        labels\n        waitingForOwner\n        deferUntil\n        dueAt\n        revision\n        work\n        createdAt\n        updatedAt\n        project {\n          id\n          key\n          name\n          colourSlot\n          work\n          confirmed\n        }\n        stats {\n          lastChange {\n            at\n            agent\n            session\n          }\n        }\n      }\n    }\n  }\n  taskCounts(filter: $filter) {\n    total\n    byStatus {\n      status\n      count\n    }\n    byBoardColumn {\n      status\n      count\n    }\n  }\n  viewCounts(projects: $projects, org: $org) {\n    view\n    count\n  }\n  waitingForMe(projects: $projects, org: $org, first: 1) {\n    totalCount\n  }\n}\n\nfragment TaskBoardCard on Task {\n  id\n  rowId\n  displayId\n  title\n  status\n  storedStatus\n  isBlocked\n  priority\n  revision\n  waitingForOwner\n  work\n  blockedReason\n  createdAt\n  updatedAt\n  project {\n    key\n    colourSlot\n    confirmed\n    id\n  }\n}\n\nfragment TaskList_row on Task {\n  id\n  rowId\n  displayId\n  type\n  title\n  status\n  storedStatus\n  isBlocked\n  blockedReason\n  priority\n  size\n  hours\n  labels\n  deferUntil\n  dueAt\n  revision\n  work\n  createdAt\n  updatedAt\n  project {\n    id\n    key\n    name\n    colourSlot\n    work\n    confirmed\n  }\n  stats {\n    lastChange {\n      at\n      agent\n      session\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "f0767cd20b83125d189321bb1162663a";

export default node;

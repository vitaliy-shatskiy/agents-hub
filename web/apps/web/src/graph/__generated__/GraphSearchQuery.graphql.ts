/**
 * @generated SignedSource<<74311f7c941cadc9efb1a0c1ceac28d4>>
 * @relayHash 188172a19507f4ea3d209b6e415b08d2
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID e54fe1da8dfb6780587774884612408807268890eb5716e2b8de82602ccf3e0a

import { ConcreteRequest } from 'relay-runtime';
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type GraphSearchQuery$variables = {
  scope?: GraphScopeInput | null | undefined;
  text: string;
};
export type GraphSearchQuery$data = {
  readonly graphSearch: {
    readonly capped: boolean;
    readonly nodes: ReadonlyArray<{
      readonly key: string;
      readonly kind: string;
      readonly label: string;
      readonly ref: string;
      readonly task: {
        readonly code: string;
        readonly colourSlot: number | null | undefined;
        readonly project: string;
        readonly status: string;
        readonly title: string;
      } | null | undefined;
      readonly unresolved: boolean;
      readonly work: boolean;
    }>;
  };
};
export type GraphSearchQuery = {
  response: GraphSearchQuery$data;
  variables: GraphSearchQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "text"
},
v2 = [
  {
    "kind": "Variable",
    "name": "scope",
    "variableName": "scope"
  },
  {
    "kind": "Variable",
    "name": "text",
    "variableName": "text"
  }
],
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "capped",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "ref",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "key",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "label",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "unresolved",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphTaskState",
  "kind": "LinkedField",
  "name": "task",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "code",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "title",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "status",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "project",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "colourSlot",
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
    "name": "GraphSearchQuery",
    "selections": [
      {
        "alias": null,
        "args": (v2/*:: as any*/),
        "concreteType": "GraphSearch",
        "kind": "LinkedField",
        "name": "graphSearch",
        "plural": false,
        "selections": [
          (v3/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "nodes",
            "plural": true,
            "selections": [
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              (v10/*:: as any*/)
            ],
            "storageKey": null
          }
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
    "name": "GraphSearchQuery",
    "selections": [
      {
        "alias": null,
        "args": (v2/*:: as any*/),
        "concreteType": "GraphSearch",
        "kind": "LinkedField",
        "name": "graphSearch",
        "plural": false,
        "selections": [
          (v3/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "nodes",
            "plural": true,
            "selections": [
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              (v10/*:: as any*/),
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
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "188172a19507f4ea3d209b6e415b08d2",
    "id": "e54fe1da8dfb6780587774884612408807268890eb5716e2b8de82602ccf3e0a",
    "metadata": {},
    "name": "GraphSearchQuery",
    "operationKind": "query",
    "text": "query GraphSearchQuery(\n  $text: String!\n  $scope: GraphScopeInput\n) {\n  graphSearch(text: $text, scope: $scope) {\n    capped\n    nodes {\n      ref\n      kind\n      key\n      label\n      work\n      unresolved\n      task {\n        code\n        title\n        status\n        project\n        colourSlot\n      }\n      id\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "cfdaffff8aeaf0d095083e8ba09ea82d";

export default node;

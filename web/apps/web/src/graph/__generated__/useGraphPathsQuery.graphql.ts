/**
 * @generated SignedSource<<84bc0032765fe3f9405e6dadf2f85a3a>>
 * @relayHash a2fad33920f2786714c4f487eac39c36
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID e083bb674bd2a2c7ae4b41c87b013064f5762f6bcc175e65c83b8dcb9b6ae019

import { ConcreteRequest } from 'relay-runtime';
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useGraphPathsQuery$variables = {
  from: string;
  scope?: GraphScopeInput | null | undefined;
  to: string;
};
export type useGraphPathsQuery$data = {
  readonly graphPaths: {
    readonly from: {
      readonly fact: {
        readonly retired: boolean;
        readonly stale: boolean;
        readonly staleReason: string | null | undefined;
      } | null | undefined;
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
    };
    readonly maxSteps: number;
    readonly others: ReadonlyArray<{
      readonly confidence: number;
      readonly from: string;
      readonly id: string;
      readonly kind: string;
      readonly origin: string;
      readonly sourcePath: string | null | undefined;
      readonly to: string;
      readonly work: boolean;
    }>;
    readonly paths: ReadonlyArray<{
      readonly edges: ReadonlyArray<{
        readonly confidence: number;
        readonly from: string;
        readonly id: string;
        readonly kind: string;
        readonly origin: string;
        readonly sourcePath: string | null | undefined;
        readonly to: string;
        readonly work: boolean;
      }>;
      readonly nodes: ReadonlyArray<{
        readonly fact: {
          readonly retired: boolean;
          readonly stale: boolean;
          readonly staleReason: string | null | undefined;
        } | null | undefined;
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
    }>;
    readonly to: {
      readonly fact: {
        readonly retired: boolean;
        readonly stale: boolean;
        readonly staleReason: string | null | undefined;
      } | null | undefined;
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
    };
  };
};
export type useGraphPathsQuery = {
  response: useGraphPathsQuery$data;
  variables: useGraphPathsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "from"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "to"
},
v3 = [
  {
    "kind": "Variable",
    "name": "from",
    "variableName": "from"
  },
  {
    "kind": "Variable",
    "name": "scope",
    "variableName": "scope"
  },
  {
    "kind": "Variable",
    "name": "to",
    "variableName": "to"
  }
],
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
  "concreteType": "GraphFactState",
  "kind": "LinkedField",
  "name": "fact",
  "plural": false,
  "selections": [
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "stale",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "retired",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "staleReason",
      "storageKey": null
    }
  ],
  "storageKey": null
},
v11 = {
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
},
v12 = [
  (v4/*:: as any*/),
  (v5/*:: as any*/),
  (v6/*:: as any*/),
  (v7/*:: as any*/),
  (v8/*:: as any*/),
  (v9/*:: as any*/),
  (v10/*:: as any*/),
  (v11/*:: as any*/)
],
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v14 = [
  (v13/*:: as any*/),
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "from",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "to",
    "storageKey": null
  },
  (v5/*:: as any*/),
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "origin",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "sourcePath",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "confidence",
    "storageKey": null
  },
  (v8/*:: as any*/)
],
v15 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphEdge",
  "kind": "LinkedField",
  "name": "edges",
  "plural": true,
  "selections": (v14/*:: as any*/),
  "storageKey": null
},
v16 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphEdge",
  "kind": "LinkedField",
  "name": "others",
  "plural": true,
  "selections": (v14/*:: as any*/),
  "storageKey": null
},
v17 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "maxSteps",
  "storageKey": null
},
v18 = [
  (v4/*:: as any*/),
  (v5/*:: as any*/),
  (v6/*:: as any*/),
  (v7/*:: as any*/),
  (v8/*:: as any*/),
  (v9/*:: as any*/),
  (v10/*:: as any*/),
  (v11/*:: as any*/),
  (v13/*:: as any*/)
];
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "useGraphPathsQuery",
    "selections": [
      {
        "alias": null,
        "args": (v3/*:: as any*/),
        "concreteType": "GraphPaths",
        "kind": "LinkedField",
        "name": "graphPaths",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "from",
            "plural": false,
            "selections": (v12/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "to",
            "plural": false,
            "selections": (v12/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphPath",
            "kind": "LinkedField",
            "name": "paths",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "GraphNode",
                "kind": "LinkedField",
                "name": "nodes",
                "plural": true,
                "selections": (v12/*:: as any*/),
                "storageKey": null
              },
              (v15/*:: as any*/)
            ],
            "storageKey": null
          },
          (v16/*:: as any*/),
          (v17/*:: as any*/)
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
      (v0/*:: as any*/),
      (v2/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useGraphPathsQuery",
    "selections": [
      {
        "alias": null,
        "args": (v3/*:: as any*/),
        "concreteType": "GraphPaths",
        "kind": "LinkedField",
        "name": "graphPaths",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "from",
            "plural": false,
            "selections": (v18/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "to",
            "plural": false,
            "selections": (v18/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphPath",
            "kind": "LinkedField",
            "name": "paths",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "GraphNode",
                "kind": "LinkedField",
                "name": "nodes",
                "plural": true,
                "selections": (v18/*:: as any*/),
                "storageKey": null
              },
              (v15/*:: as any*/)
            ],
            "storageKey": null
          },
          (v16/*:: as any*/),
          (v17/*:: as any*/)
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "a2fad33920f2786714c4f487eac39c36",
    "id": "e083bb674bd2a2c7ae4b41c87b013064f5762f6bcc175e65c83b8dcb9b6ae019",
    "metadata": {},
    "name": "useGraphPathsQuery",
    "operationKind": "query",
    "text": "query useGraphPathsQuery(\n  $from: String!\n  $to: String!\n  $scope: GraphScopeInput\n) {\n  graphPaths(from: $from, to: $to, scope: $scope) {\n    from {\n      ref\n      kind\n      key\n      label\n      work\n      unresolved\n      fact {\n        stale\n        retired\n        staleReason\n      }\n      task {\n        code\n        title\n        status\n        project\n        colourSlot\n      }\n      id\n    }\n    to {\n      ref\n      kind\n      key\n      label\n      work\n      unresolved\n      fact {\n        stale\n        retired\n        staleReason\n      }\n      task {\n        code\n        title\n        status\n        project\n        colourSlot\n      }\n      id\n    }\n    paths {\n      nodes {\n        ref\n        kind\n        key\n        label\n        work\n        unresolved\n        fact {\n          stale\n          retired\n          staleReason\n        }\n        task {\n          code\n          title\n          status\n          project\n          colourSlot\n        }\n        id\n      }\n      edges {\n        id\n        from\n        to\n        kind\n        origin\n        sourcePath\n        confidence\n        work\n      }\n    }\n    others {\n      id\n      from\n      to\n      kind\n      origin\n      sourcePath\n      confidence\n      work\n    }\n    maxSteps\n  }\n}\n"
  }
};
})();

(node as any).hash = "07f4ee8e39148a3d61fe99d793d9062b";

export default node;

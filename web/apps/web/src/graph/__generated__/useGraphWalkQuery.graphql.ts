/**
 * @generated SignedSource<<131c6df909dd5f5e80bb178a21b9a3e5>>
 * @relayHash 16894bfeb33475325d638af7118fb377
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID d32a705c1bfc7d05cc2d9dcf1297a248d8f9e8b825f978cffd40e803b3d88d3f

import { ConcreteRequest } from 'relay-runtime';
export type GraphDirection = "BOTH" | "IN" | "OUT" | "%future added value";
export type GraphWalkMode = "IMPACT" | "NEIGHBOURHOOD" | "%future added value";
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useGraphWalkQuery$variables = {
  asOf?: string | null | undefined;
  depth: number;
  focus: string;
  mode: GraphWalkMode;
  scope?: GraphScopeInput | null | undefined;
};
export type useGraphWalkQuery$data = {
  readonly graphWalk: {
    readonly asOf: {
      readonly addedEdges: number;
      readonly addedNodes: number;
      readonly after: ReadonlyArray<string>;
      readonly at: string;
      readonly atLeast: boolean;
      readonly before: ReadonlyArray<string>;
      readonly removedEdges: number;
      readonly removedNodes: number;
    } | null | undefined;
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
    readonly edgesCapped: boolean;
    readonly edgesTotal: number;
    readonly focus: {
      readonly ref: string;
    };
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
    readonly nodesCapped: boolean;
    readonly rules: ReadonlyArray<{
      readonly direction: GraphDirection;
      readonly kind: string;
    }>;
  };
};
export type useGraphWalkQuery = {
  response: useGraphWalkQuery$data;
  variables: useGraphWalkQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "asOf"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "depth"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "focus"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "mode"
},
v4 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v5 = [
  {
    "kind": "Variable",
    "name": "asOf",
    "variableName": "asOf"
  },
  {
    "kind": "Variable",
    "name": "depth",
    "variableName": "depth"
  },
  {
    "kind": "Variable",
    "name": "focus",
    "variableName": "focus"
  },
  {
    "kind": "Variable",
    "name": "mode",
    "variableName": "mode"
  },
  {
    "kind": "Variable",
    "name": "scope",
    "variableName": "scope"
  }
],
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "ref",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "key",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "label",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "unresolved",
  "storageKey": null
},
v12 = {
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
v13 = {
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
v14 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v15 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphEdge",
  "kind": "LinkedField",
  "name": "edges",
  "plural": true,
  "selections": [
    (v14/*:: as any*/),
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
    (v7/*:: as any*/),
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
    (v10/*:: as any*/)
  ],
  "storageKey": null
},
v16 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphWalkRule",
  "kind": "LinkedField",
  "name": "rules",
  "plural": true,
  "selections": [
    (v7/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "direction",
      "storageKey": null
    }
  ],
  "storageKey": null
},
v17 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "nodesCapped",
  "storageKey": null
},
v18 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "edgesTotal",
  "storageKey": null
},
v19 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "edgesCapped",
  "storageKey": null
},
v20 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphAsOf",
  "kind": "LinkedField",
  "name": "asOf",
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
      "name": "addedNodes",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "removedNodes",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "addedEdges",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "removedEdges",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "atLeast",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "before",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "after",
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
    "name": "useGraphWalkQuery",
    "selections": [
      {
        "alias": null,
        "args": (v5/*:: as any*/),
        "concreteType": "GraphWalk",
        "kind": "LinkedField",
        "name": "graphWalk",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "focus",
            "plural": false,
            "selections": [
              (v6/*:: as any*/)
            ],
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "nodes",
            "plural": true,
            "selections": [
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              (v10/*:: as any*/),
              (v11/*:: as any*/),
              (v12/*:: as any*/),
              (v13/*:: as any*/)
            ],
            "storageKey": null
          },
          (v15/*:: as any*/),
          (v16/*:: as any*/),
          (v17/*:: as any*/),
          (v18/*:: as any*/),
          (v19/*:: as any*/),
          (v20/*:: as any*/)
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
      (v2/*:: as any*/),
      (v3/*:: as any*/),
      (v1/*:: as any*/),
      (v4/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useGraphWalkQuery",
    "selections": [
      {
        "alias": null,
        "args": (v5/*:: as any*/),
        "concreteType": "GraphWalk",
        "kind": "LinkedField",
        "name": "graphWalk",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "focus",
            "plural": false,
            "selections": [
              (v6/*:: as any*/),
              (v14/*:: as any*/)
            ],
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "nodes",
            "plural": true,
            "selections": [
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              (v10/*:: as any*/),
              (v11/*:: as any*/),
              (v12/*:: as any*/),
              (v13/*:: as any*/),
              (v14/*:: as any*/)
            ],
            "storageKey": null
          },
          (v15/*:: as any*/),
          (v16/*:: as any*/),
          (v17/*:: as any*/),
          (v18/*:: as any*/),
          (v19/*:: as any*/),
          (v20/*:: as any*/)
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "16894bfeb33475325d638af7118fb377",
    "id": "d32a705c1bfc7d05cc2d9dcf1297a248d8f9e8b825f978cffd40e803b3d88d3f",
    "metadata": {},
    "name": "useGraphWalkQuery",
    "operationKind": "query",
    "text": "query useGraphWalkQuery(\n  $focus: String!\n  $mode: GraphWalkMode!\n  $depth: Int!\n  $scope: GraphScopeInput\n  $asOf: DateTime\n) {\n  graphWalk(focus: $focus, mode: $mode, depth: $depth, scope: $scope, asOf: $asOf) {\n    focus {\n      ref\n      id\n    }\n    nodes {\n      ref\n      kind\n      key\n      label\n      work\n      unresolved\n      fact {\n        stale\n        retired\n        staleReason\n      }\n      task {\n        code\n        title\n        status\n        project\n        colourSlot\n      }\n      id\n    }\n    edges {\n      id\n      from\n      to\n      kind\n      origin\n      sourcePath\n      confidence\n      work\n    }\n    rules {\n      kind\n      direction\n    }\n    nodesCapped\n    edgesTotal\n    edgesCapped\n    asOf {\n      at\n      addedNodes\n      removedNodes\n      addedEdges\n      removedEdges\n      atLeast\n      before\n      after\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "8666cd404f781d7d53c710990bf19632";

export default node;

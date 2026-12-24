/**
 * @generated SignedSource<<2b5b64c13599418f265dbc21718bb12f>>
 * @relayHash f05edab5b113d7693e796a9338ac32f4
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 6e1ea3753b51c344f2884fd0e58722be38531546d72c003c1f8c959fb1f287ca

import { ConcreteRequest } from 'relay-runtime';
export type AtlasViewId = "DATA_MODEL" | "DECISIONS" | "DEPLOYMENT" | "DYNAMIC" | "HOOKS" | "LANDSCAPE" | "MATRIX" | "PROJECT" | "%future added value";
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useAtlasNodeQuery$variables = {
  asOf?: string | null | undefined;
  ref: string;
  scope?: GraphScopeInput | null | undefined;
  view: AtlasViewId;
};
export type useAtlasNodeQuery$data = {
  readonly atlasNode: {
    readonly asOf: string | null | undefined;
    readonly edges: {
      readonly edges: ReadonlyArray<{
        readonly node: {
          readonly edge: {
            readonly from: string;
            readonly id: string;
            readonly kind: string;
            readonly origin: string;
            readonly sourcePath: string | null | undefined;
            readonly to: string;
            readonly work: boolean;
          };
          readonly other: {
            readonly key: string;
            readonly kind: string;
            readonly label: string;
            readonly ref: string;
            readonly unresolved: boolean;
            readonly work: boolean;
          };
          readonly outgoing: boolean;
        };
      }>;
    };
    readonly node: {
      readonly attrs: ReadonlyArray<{
        readonly json: string;
        readonly line: number | null | undefined;
        readonly origin: string;
        readonly sourcePath: string;
      }>;
      readonly key: string;
      readonly kind: string;
      readonly label: string;
      readonly line: number | null | undefined;
      readonly offSwitch: string | null | undefined;
      readonly projectKeys: ReadonlyArray<string>;
      readonly ref: string;
      readonly sourceChanged: {
        readonly at: string;
        readonly path: string;
      } | null | undefined;
      readonly sourcePath: string | null | undefined;
      readonly unresolved: boolean;
      readonly work: boolean;
    };
  } | null | undefined;
};
export type useAtlasNodeQuery = {
  response: useAtlasNodeQuery$data;
  variables: useAtlasNodeQuery$variables;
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
  "name": "ref"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "view"
},
v4 = [
  {
    "kind": "Variable",
    "name": "asOf",
    "variableName": "asOf"
  },
  {
    "kind": "Variable",
    "name": "ref",
    "variableName": "ref"
  },
  {
    "kind": "Variable",
    "name": "scope",
    "variableName": "scope"
  },
  {
    "kind": "Variable",
    "name": "view",
    "variableName": "view"
  }
],
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "ref",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "key",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "label",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "unresolved",
  "storageKey": null
},
v11 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "origin",
  "storageKey": null
},
v12 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "sourcePath",
  "storageKey": null
},
v13 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "line",
  "storageKey": null
},
v14 = {
  "alias": null,
  "args": null,
  "concreteType": "AtlasNode",
  "kind": "LinkedField",
  "name": "node",
  "plural": false,
  "selections": [
    (v5/*:: as any*/),
    (v6/*:: as any*/),
    (v7/*:: as any*/),
    (v8/*:: as any*/),
    (v9/*:: as any*/),
    (v10/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "concreteType": "AtlasNodeAttr",
      "kind": "LinkedField",
      "name": "attrs",
      "plural": true,
      "selections": [
        (v11/*:: as any*/),
        (v12/*:: as any*/),
        (v13/*:: as any*/),
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "json",
          "storageKey": null
        }
      ],
      "storageKey": null
    },
    (v12/*:: as any*/),
    (v13/*:: as any*/),
    {
      "alias": null,
      "args": null,
      "concreteType": "AtlasSourceChange",
      "kind": "LinkedField",
      "name": "sourceChanged",
      "plural": false,
      "selections": [
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "path",
          "storageKey": null
        },
        {
          "alias": null,
          "args": null,
          "kind": "ScalarField",
          "name": "at",
          "storageKey": null
        }
      ],
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "offSwitch",
      "storageKey": null
    },
    {
      "alias": null,
      "args": null,
      "kind": "ScalarField",
      "name": "projectKeys",
      "storageKey": null
    }
  ],
  "storageKey": null
},
v15 = [
  {
    "kind": "Literal",
    "name": "first",
    "value": 100
  }
],
v16 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v17 = {
  "alias": null,
  "args": null,
  "concreteType": "GraphEdge",
  "kind": "LinkedField",
  "name": "edge",
  "plural": false,
  "selections": [
    (v16/*:: as any*/),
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
    (v6/*:: as any*/),
    (v11/*:: as any*/),
    (v12/*:: as any*/),
    (v9/*:: as any*/)
  ],
  "storageKey": null
},
v18 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "outgoing",
  "storageKey": null
},
v19 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "asOf",
  "storageKey": null
};
return {
  "fragment": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "useAtlasNodeQuery",
    "selections": [
      {
        "alias": null,
        "args": (v4/*:: as any*/),
        "concreteType": "AtlasNodeDetail",
        "kind": "LinkedField",
        "name": "atlasNode",
        "plural": false,
        "selections": [
          (v14/*:: as any*/),
          {
            "alias": null,
            "args": (v15/*:: as any*/),
            "concreteType": "GraphNodeEdgeConnection",
            "kind": "LinkedField",
            "name": "edges",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "GraphNodeEdgeEdge",
                "kind": "LinkedField",
                "name": "edges",
                "plural": true,
                "selections": [
                  {
                    "alias": null,
                    "args": null,
                    "concreteType": "GraphNodeEdge",
                    "kind": "LinkedField",
                    "name": "node",
                    "plural": false,
                    "selections": [
                      (v17/*:: as any*/),
                      {
                        "alias": null,
                        "args": null,
                        "concreteType": "GraphNode",
                        "kind": "LinkedField",
                        "name": "other",
                        "plural": false,
                        "selections": [
                          (v5/*:: as any*/),
                          (v6/*:: as any*/),
                          (v7/*:: as any*/),
                          (v8/*:: as any*/),
                          (v9/*:: as any*/),
                          (v10/*:: as any*/)
                        ],
                        "storageKey": null
                      },
                      (v18/*:: as any*/)
                    ],
                    "storageKey": null
                  }
                ],
                "storageKey": null
              }
            ],
            "storageKey": "edges(first:100)"
          },
          (v19/*:: as any*/)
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
      (v3/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useAtlasNodeQuery",
    "selections": [
      {
        "alias": null,
        "args": (v4/*:: as any*/),
        "concreteType": "AtlasNodeDetail",
        "kind": "LinkedField",
        "name": "atlasNode",
        "plural": false,
        "selections": [
          (v14/*:: as any*/),
          {
            "alias": null,
            "args": (v15/*:: as any*/),
            "concreteType": "GraphNodeEdgeConnection",
            "kind": "LinkedField",
            "name": "edges",
            "plural": false,
            "selections": [
              {
                "alias": null,
                "args": null,
                "concreteType": "GraphNodeEdgeEdge",
                "kind": "LinkedField",
                "name": "edges",
                "plural": true,
                "selections": [
                  {
                    "alias": null,
                    "args": null,
                    "concreteType": "GraphNodeEdge",
                    "kind": "LinkedField",
                    "name": "node",
                    "plural": false,
                    "selections": [
                      (v17/*:: as any*/),
                      {
                        "alias": null,
                        "args": null,
                        "concreteType": "GraphNode",
                        "kind": "LinkedField",
                        "name": "other",
                        "plural": false,
                        "selections": [
                          (v5/*:: as any*/),
                          (v6/*:: as any*/),
                          (v7/*:: as any*/),
                          (v8/*:: as any*/),
                          (v9/*:: as any*/),
                          (v10/*:: as any*/),
                          (v16/*:: as any*/)
                        ],
                        "storageKey": null
                      },
                      (v18/*:: as any*/)
                    ],
                    "storageKey": null
                  }
                ],
                "storageKey": null
              }
            ],
            "storageKey": "edges(first:100)"
          },
          (v19/*:: as any*/)
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "f05edab5b113d7693e796a9338ac32f4",
    "id": "6e1ea3753b51c344f2884fd0e58722be38531546d72c003c1f8c959fb1f287ca",
    "metadata": {},
    "name": "useAtlasNodeQuery",
    "operationKind": "query",
    "text": "query useAtlasNodeQuery(\n  $view: AtlasViewId!\n  $ref: String!\n  $scope: GraphScopeInput\n  $asOf: DateTime\n) {\n  atlasNode(view: $view, ref: $ref, scope: $scope, asOf: $asOf) {\n    node {\n      ref\n      kind\n      key\n      label\n      work\n      unresolved\n      attrs {\n        origin\n        sourcePath\n        line\n        json\n      }\n      sourcePath\n      line\n      sourceChanged {\n        path\n        at\n      }\n      offSwitch\n      projectKeys\n    }\n    edges(first: 100) {\n      edges {\n        node {\n          edge {\n            id\n            from\n            to\n            kind\n            origin\n            sourcePath\n            work\n          }\n          other {\n            ref\n            kind\n            key\n            label\n            work\n            unresolved\n            id\n          }\n          outgoing\n        }\n      }\n    }\n    asOf\n  }\n}\n"
  }
};
})();

(node as any).hash = "bb3764534c7d0bf0271496c50824c871";

export default node;

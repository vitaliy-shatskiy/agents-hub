/**
 * @generated SignedSource<<f604b1806b6617745f1cd5cd5269d988>>
 * @relayHash 7404b0443f5e526f00c713017798f122
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 12ada8f0e689bb4a9ae0591fdb9c51491f76807832f4e537c1ed17574ba68d85

import { ConcreteRequest } from 'relay-runtime';
export type AtlasViewId = "DATA_MODEL" | "DECISIONS" | "DEPLOYMENT" | "DYNAMIC" | "HOOKS" | "LANDSCAPE" | "MATRIX" | "PROJECT" | "%future added value";
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useAtlasViewQuery$variables = {
  asOf?: string | null | undefined;
  scope?: GraphScopeInput | null | undefined;
  view: AtlasViewId;
};
export type useAtlasViewQuery$data = {
  readonly atlasView: {
    readonly asOf: string | null | undefined;
    readonly attrsCapped: boolean;
    readonly edges: ReadonlyArray<{
      readonly attrs: string | null | undefined;
      readonly from: string;
      readonly id: string;
      readonly kind: string;
      readonly line: number | null | undefined;
      readonly origin: string;
      readonly sourcePath: string | null | undefined;
      readonly to: string;
      readonly work: boolean;
    }>;
    readonly edgesCapped: boolean;
    readonly edgesTotal: number;
    readonly generation: {
      readonly at: string;
      readonly id: string;
    } | null | undefined;
    readonly nodes: ReadonlyArray<{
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
    }>;
    readonly nodesCapped: boolean;
    readonly readAt: string;
    readonly view: AtlasViewId;
  };
};
export type useAtlasViewQuery = {
  response: useAtlasViewQuery$data;
  variables: useAtlasViewQuery$variables;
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
  "name": "scope"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "view"
},
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "work",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "origin",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "sourcePath",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "line",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "at",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v10 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "asOf",
        "variableName": "asOf"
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
    "concreteType": "AtlasSet",
    "kind": "LinkedField",
    "name": "atlasView",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "view",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasNode",
        "kind": "LinkedField",
        "name": "nodes",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "ref",
            "storageKey": null
          },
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
            "name": "label",
            "storageKey": null
          },
          (v4/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "unresolved",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "AtlasNodeAttr",
            "kind": "LinkedField",
            "name": "attrs",
            "plural": true,
            "selections": [
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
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
          (v6/*:: as any*/),
          (v7/*:: as any*/),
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
              (v8/*:: as any*/)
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
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasEdge",
        "kind": "LinkedField",
        "name": "edges",
        "plural": true,
        "selections": [
          (v9/*:: as any*/),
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
          (v3/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "attrs",
            "storageKey": null
          },
          (v4/*:: as any*/)
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "nodesCapped",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "edgesCapped",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "edgesTotal",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "attrsCapped",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasGeneration",
        "kind": "LinkedField",
        "name": "generation",
        "plural": false,
        "selections": [
          (v9/*:: as any*/),
          (v8/*:: as any*/)
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "asOf",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "readAt",
        "storageKey": null
      }
    ],
    "storageKey": null
  }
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
    "name": "useAtlasViewQuery",
    "selections": (v10/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v2/*:: as any*/),
      (v1/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useAtlasViewQuery",
    "selections": (v10/*:: as any*/)
  },
  "params": {
    "cacheID": "7404b0443f5e526f00c713017798f122",
    "id": "12ada8f0e689bb4a9ae0591fdb9c51491f76807832f4e537c1ed17574ba68d85",
    "metadata": {},
    "name": "useAtlasViewQuery",
    "operationKind": "query",
    "text": "query useAtlasViewQuery(\n  $view: AtlasViewId!\n  $scope: GraphScopeInput\n  $asOf: DateTime\n) {\n  atlasView(view: $view, scope: $scope, asOf: $asOf) {\n    view\n    nodes {\n      ref\n      kind\n      key\n      label\n      work\n      unresolved\n      attrs {\n        origin\n        sourcePath\n        line\n        json\n      }\n      sourcePath\n      line\n      sourceChanged {\n        path\n        at\n      }\n      offSwitch\n      projectKeys\n    }\n    edges {\n      id\n      from\n      to\n      kind\n      origin\n      sourcePath\n      line\n      attrs\n      work\n    }\n    nodesCapped\n    edgesCapped\n    edgesTotal\n    attrsCapped\n    generation {\n      id\n      at\n    }\n    asOf\n    readAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "e7a029b893c8c109e54b2a36104b506f";

export default node;

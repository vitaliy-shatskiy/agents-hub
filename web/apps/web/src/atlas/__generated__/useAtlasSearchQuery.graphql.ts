/**
 * @generated SignedSource<<5196ef968116597492c28340b6a276f6>>
 * @relayHash b4041462c419335269f29796d112b95f
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 89c6e1bf382df120a33e3cc158d6d27e198bf1c9d1f5fd9c98dd1b4eba7cbfdb

import { ConcreteRequest } from 'relay-runtime';
export type AtlasViewId = "DATA_MODEL" | "DECISIONS" | "DEPLOYMENT" | "DYNAMIC" | "HOOKS" | "LANDSCAPE" | "MATRIX" | "PROJECT" | "%future added value";
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useAtlasSearchQuery$variables = {
  scope?: GraphScopeInput | null | undefined;
  text: string;
};
export type useAtlasSearchQuery$data = {
  readonly atlasSearch: ReadonlyArray<{
    readonly hits: ReadonlyArray<{
      readonly key: string;
      readonly kind: string;
      readonly label: string;
      readonly ref: string;
      readonly work: boolean;
    }>;
    readonly total: number;
    readonly view: AtlasViewId;
  }>;
};
export type useAtlasSearchQuery = {
  response: useAtlasSearchQuery$data;
  variables: useAtlasSearchQuery$variables;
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
    "alias": null,
    "args": [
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
    "concreteType": "AtlasHitGroup",
    "kind": "LinkedField",
    "name": "atlasSearch",
    "plural": true,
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
        "kind": "ScalarField",
        "name": "total",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasNode",
        "kind": "LinkedField",
        "name": "hits",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "ref",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "kind",
            "storageKey": null
          },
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
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "work",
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
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v1/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "useAtlasSearchQuery",
    "selections": (v2/*:: as any*/),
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
    "name": "useAtlasSearchQuery",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "b4041462c419335269f29796d112b95f",
    "id": "89c6e1bf382df120a33e3cc158d6d27e198bf1c9d1f5fd9c98dd1b4eba7cbfdb",
    "metadata": {},
    "name": "useAtlasSearchQuery",
    "operationKind": "query",
    "text": "query useAtlasSearchQuery(\n  $text: String!\n  $scope: GraphScopeInput\n) {\n  atlasSearch(text: $text, scope: $scope) {\n    view\n    total\n    hits {\n      ref\n      kind\n      key\n      label\n      work\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "fbae4844946cbe0996972cde50d0c861";

export default node;

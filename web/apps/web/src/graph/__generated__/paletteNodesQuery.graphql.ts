/**
 * @generated SignedSource<<d5bbc53a8e38528da8b39a67bb7aa4bc>>
 * @relayHash 821cde685858efc19778eada6b00f581
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID de4f53ec9d3204a656275773bb50744b681411d2d9ba0779918c4bbadc8fad5a

import { ConcreteRequest } from 'relay-runtime';
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type paletteNodesQuery$variables = {
  scope?: GraphScopeInput | null | undefined;
  text: string;
};
export type paletteNodesQuery$data = {
  readonly graphSearch: {
    readonly nodes: ReadonlyArray<{
      readonly key: string;
      readonly kind: string;
      readonly label: string;
      readonly ref: string;
      readonly task: {
        readonly code: string;
        readonly title: string;
      } | null | undefined;
      readonly unresolved: boolean;
    }>;
  };
};
export type paletteNodesQuery = {
  response: paletteNodesQuery$data;
  variables: paletteNodesQuery$variables;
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
  "name": "ref",
  "storageKey": null
},
v4 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "kind",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "key",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "label",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "unresolved",
  "storageKey": null
},
v8 = {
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
    "name": "paletteNodesQuery",
    "selections": [
      {
        "alias": null,
        "args": (v2/*:: as any*/),
        "concreteType": "GraphSearch",
        "kind": "LinkedField",
        "name": "graphSearch",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "nodes",
            "plural": true,
            "selections": [
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/)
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
    "name": "paletteNodesQuery",
    "selections": [
      {
        "alias": null,
        "args": (v2/*:: as any*/),
        "concreteType": "GraphSearch",
        "kind": "LinkedField",
        "name": "graphSearch",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "GraphNode",
            "kind": "LinkedField",
            "name": "nodes",
            "plural": true,
            "selections": [
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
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
    "cacheID": "821cde685858efc19778eada6b00f581",
    "id": "de4f53ec9d3204a656275773bb50744b681411d2d9ba0779918c4bbadc8fad5a",
    "metadata": {},
    "name": "paletteNodesQuery",
    "operationKind": "query",
    "text": "query paletteNodesQuery(\n  $text: String!\n  $scope: GraphScopeInput\n) {\n  graphSearch(text: $text, scope: $scope) {\n    nodes {\n      ref\n      kind\n      key\n      label\n      unresolved\n      task {\n        code\n        title\n      }\n      id\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "2fb39d74bab84c5959bb16bb52f98db4";

export default node;

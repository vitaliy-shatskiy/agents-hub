/**
 * @generated SignedSource<<17d0c19eb163e5a8f31d7714867f1681>>
 * @relayHash 1232b315d04ba889fe211b0f83a6835d
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID b4ac3c80df5cfff8b0afdf2abb24c3eeb863b984b9ec1c89db1e876af4ade0f1

import { ConcreteRequest } from 'relay-runtime';
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useGraphStartQuery$variables = {
  scope?: GraphScopeInput | null | undefined;
};
export type useGraphStartQuery$data = {
  readonly graphStart: ReadonlyArray<{
    readonly key: string;
    readonly kind: string;
    readonly label: string;
    readonly ref: string;
    readonly task: {
      readonly code: string;
      readonly title: string;
    } | null | undefined;
    readonly unresolved: boolean;
  }> | null | undefined;
};
export type useGraphStartQuery = {
  response: useGraphStartQuery$data;
  variables: useGraphStartQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "scope"
  }
],
v1 = [
  {
    "kind": "Variable",
    "name": "scope",
    "variableName": "scope"
  }
],
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "ref",
  "storageKey": null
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
  "name": "key",
  "storageKey": null
},
v5 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "label",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "unresolved",
  "storageKey": null
},
v7 = {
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
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "useGraphStartQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "GraphNode",
        "kind": "LinkedField",
        "name": "graphStart",
        "plural": true,
        "selections": [
          (v2/*:: as any*/),
          (v3/*:: as any*/),
          (v4/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/)
        ],
        "storageKey": null
      }
    ],
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "useGraphStartQuery",
    "selections": [
      {
        "alias": null,
        "args": (v1/*:: as any*/),
        "concreteType": "GraphNode",
        "kind": "LinkedField",
        "name": "graphStart",
        "plural": true,
        "selections": [
          (v2/*:: as any*/),
          (v3/*:: as any*/),
          (v4/*:: as any*/),
          (v5/*:: as any*/),
          (v6/*:: as any*/),
          (v7/*:: as any*/),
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
    ]
  },
  "params": {
    "cacheID": "1232b315d04ba889fe211b0f83a6835d",
    "id": "b4ac3c80df5cfff8b0afdf2abb24c3eeb863b984b9ec1c89db1e876af4ade0f1",
    "metadata": {},
    "name": "useGraphStartQuery",
    "operationKind": "query",
    "text": "query useGraphStartQuery(\n  $scope: GraphScopeInput\n) {\n  graphStart(scope: $scope) {\n    ref\n    kind\n    key\n    label\n    unresolved\n    task {\n      code\n      title\n    }\n    id\n  }\n}\n"
  }
};
})();

(node as any).hash = "2a4fb3a614c24ee7882932a778185814";

export default node;

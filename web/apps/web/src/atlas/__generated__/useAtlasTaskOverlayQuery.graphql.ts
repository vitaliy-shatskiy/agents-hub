/**
 * @generated SignedSource<<3a8a45ed7a5187cac4d00a0deeb029d6>>
 * @relayHash 570c279cc811ed0d40ba27fba5f01f1d
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 614bfdc73ad3696a38e3a14f6ba428865385eb5b69fc57d45501bc869a472b4c

import { ConcreteRequest } from 'relay-runtime';
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useAtlasTaskOverlayQuery$variables = {
  containers: ReadonlyArray<string>;
  project: string;
  scope?: GraphScopeInput | null | undefined;
};
export type useAtlasTaskOverlayQuery$data = {
  readonly atlasTaskOverlay: {
    readonly containers: ReadonlyArray<{
      readonly container: string;
      readonly counts: ReadonlyArray<{
        readonly count: number;
        readonly status: string;
      }>;
    }>;
    readonly readAt: string;
    readonly total: number;
  };
};
export type useAtlasTaskOverlayQuery = {
  response: useAtlasTaskOverlayQuery$data;
  variables: useAtlasTaskOverlayQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "containers"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "project"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "scope"
},
v3 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "containers",
        "variableName": "containers"
      },
      {
        "kind": "Variable",
        "name": "project",
        "variableName": "project"
      },
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "AtlasTaskOverlay",
    "kind": "LinkedField",
    "name": "atlasTaskOverlay",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasContainerTasks",
        "kind": "LinkedField",
        "name": "containers",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "container",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "AtlasTaskCount",
            "kind": "LinkedField",
            "name": "counts",
            "plural": true,
            "selections": [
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
                "name": "count",
                "storageKey": null
              }
            ],
            "storageKey": null
          }
        ],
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
    "name": "useAtlasTaskOverlayQuery",
    "selections": (v3/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v1/*:: as any*/),
      (v0/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "useAtlasTaskOverlayQuery",
    "selections": (v3/*:: as any*/)
  },
  "params": {
    "cacheID": "570c279cc811ed0d40ba27fba5f01f1d",
    "id": "614bfdc73ad3696a38e3a14f6ba428865385eb5b69fc57d45501bc869a472b4c",
    "metadata": {},
    "name": "useAtlasTaskOverlayQuery",
    "operationKind": "query",
    "text": "query useAtlasTaskOverlayQuery(\n  $project: String!\n  $containers: [String!]!\n  $scope: GraphScopeInput\n) {\n  atlasTaskOverlay(project: $project, containers: $containers, scope: $scope) {\n    containers {\n      container\n      counts {\n        status\n        count\n      }\n    }\n    total\n    readAt\n  }\n}\n"
  }
};
})();

(node as any).hash = "fb9dc862c8d0a65b87a1c3c9e1e98112";

export default node;

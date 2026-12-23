/**
 * @generated SignedSource<<5d8f0b2295fab6568303dd4a6323034e>>
 * @relayHash 66e1f25e6a8b9f5f318c5786238df45c
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 8e25a57269ebccac66120afe553309d27d9c2ae5b3124a6c6b4611bf302593c4

import { ConcreteRequest } from 'relay-runtime';
export type AtlasViewId = "DATA_MODEL" | "DECISIONS" | "DEPLOYMENT" | "DYNAMIC" | "HOOKS" | "LANDSCAPE" | "MATRIX" | "PROJECT" | "%future added value";
export type GraphScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type useAtlasHomeQuery$variables = {
  scope?: GraphScopeInput | null | undefined;
};
export type useAtlasHomeQuery$data = {
  readonly atlasHome: {
    readonly generation: {
      readonly added: number;
      readonly at: string;
      readonly attrsChanged: number;
      readonly by: string;
      readonly counted: boolean;
      readonly countedOrgIds: ReadonlyArray<number>;
      readonly dropped: number;
      readonly id: string;
      readonly notes: number;
      readonly problems: number;
      readonly removed: number;
      readonly slots: number;
      readonly views: ReadonlyArray<AtlasViewId>;
    } | null | undefined;
    readonly readAt: string;
    readonly scenarios: ReadonlyArray<{
      readonly key: string;
      readonly label: string;
    }>;
    readonly views: ReadonlyArray<{
      readonly capped: boolean;
      readonly generatedAt: string | null | undefined;
      readonly stale: string | null | undefined;
      readonly units: ReadonlyArray<{
        readonly count: number;
        readonly unit: string;
      }>;
      readonly view: AtlasViewId;
    }>;
  };
};
export type useAtlasHomeQuery = {
  response: useAtlasHomeQuery$data;
  variables: useAtlasHomeQuery$variables;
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
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "AtlasHome",
    "kind": "LinkedField",
    "name": "atlasHome",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasViewCard",
        "kind": "LinkedField",
        "name": "views",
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
            "concreteType": "AtlasUnit",
            "kind": "LinkedField",
            "name": "units",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "unit",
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
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "capped",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "generatedAt",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "stale",
            "storageKey": null
          }
        ],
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
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "id",
            "storageKey": null
          },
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
            "name": "by",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "slots",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "added",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "removed",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "dropped",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "attrsChanged",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "problems",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "notes",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "counted",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "views",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "countedOrgIds",
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "readAt",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "AtlasScenario",
        "kind": "LinkedField",
        "name": "scenarios",
        "plural": true,
        "selections": [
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
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "useAtlasHomeQuery",
    "selections": (v1/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "useAtlasHomeQuery",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "66e1f25e6a8b9f5f318c5786238df45c",
    "id": "8e25a57269ebccac66120afe553309d27d9c2ae5b3124a6c6b4611bf302593c4",
    "metadata": {},
    "name": "useAtlasHomeQuery",
    "operationKind": "query",
    "text": "query useAtlasHomeQuery(\n  $scope: GraphScopeInput\n) {\n  atlasHome(scope: $scope) {\n    views {\n      view\n      units {\n        unit\n        count\n      }\n      capped\n      generatedAt\n      stale\n    }\n    generation {\n      id\n      at\n      by\n      slots\n      added\n      removed\n      dropped\n      attrsChanged\n      problems\n      notes\n      counted\n      views\n      countedOrgIds\n    }\n    readAt\n    scenarios {\n      key\n      label\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "ac9c8c9992ad1bda8666cf0711383c4c";

export default node;

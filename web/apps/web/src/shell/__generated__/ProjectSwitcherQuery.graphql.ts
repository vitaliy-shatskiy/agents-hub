/**
 * @generated SignedSource<<e8d9ce14a25e41abeafa924cad9335da>>
 * @relayHash da554d5ad20f5e0f277de24334d574ef
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID fd905b5b809fec0d5f58fa20c35486e269a69d6fd49b464d90aad56e59773005

import { ConcreteRequest } from 'relay-runtime';
export type ProjectSwitcherQuery$variables = Record<PropertyKey, never>;
export type ProjectSwitcherQuery$data = {
  readonly projects: {
    readonly edges: ReadonlyArray<{
      readonly node: {
        readonly colourSlot: number | null | undefined;
        readonly confirmed: boolean;
        readonly id: string;
        readonly key: string;
        readonly name: string;
        readonly work: boolean;
      };
    }>;
    readonly pageInfo: {
      readonly hasNextPage: boolean;
    };
  };
};
export type ProjectSwitcherQuery = {
  response: ProjectSwitcherQuery$data;
  variables: ProjectSwitcherQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Literal",
        "name": "first",
        "value": 50
      }
    ],
    "concreteType": "ProjectConnection",
    "kind": "LinkedField",
    "name": "projects",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "ProjectEdge",
        "kind": "LinkedField",
        "name": "edges",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "Project",
            "kind": "LinkedField",
            "name": "node",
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
                "name": "key",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "name",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "colourSlot",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "work",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "confirmed",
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
        "concreteType": "PageInfo",
        "kind": "LinkedField",
        "name": "pageInfo",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "hasNextPage",
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ],
    "storageKey": "projects(first:50)"
  }
];
return {
  "fragment": {
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "ProjectSwitcherQuery",
    "selections": (v0/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "ProjectSwitcherQuery",
    "selections": (v0/*:: as any*/)
  },
  "params": {
    "cacheID": "da554d5ad20f5e0f277de24334d574ef",
    "id": "fd905b5b809fec0d5f58fa20c35486e269a69d6fd49b464d90aad56e59773005",
    "metadata": {},
    "name": "ProjectSwitcherQuery",
    "operationKind": "query",
    "text": "query ProjectSwitcherQuery {\n  projects(first: 50) {\n    edges {\n      node {\n        id\n        key\n        name\n        colourSlot\n        work\n        confirmed\n      }\n    }\n    pageInfo {\n      hasNextPage\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "0e888b790a3e1c4d4e817f9d29db7ea6";

export default node;

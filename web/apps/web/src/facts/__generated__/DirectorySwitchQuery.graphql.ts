/**
 * @generated SignedSource<<46c2ec2e542c785b8936e03f7d7d166d>>
 * @relayHash 304a58eaf6bd486a68451c499f8d47a2
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 40ff195832e4395b73477c3aa4b001b14b423f5637b6ba20236c50da7d161233

import { ConcreteRequest } from 'relay-runtime';
export type DirectoryState = "NOT_IMPORTED" | "SHADOW" | "SWITCHED" | "SWITCHING" | "%future added value";
export type DirectorySwitchQuery$variables = Record<PropertyKey, never>;
export type DirectorySwitchQuery$data = {
  readonly memoryDirectories: {
    readonly items: ReadonlyArray<{
      readonly cards: number;
      readonly configOrder: number;
      readonly facts: number;
      readonly id: string;
      readonly importStepUp: {
        readonly action: string;
        readonly subject: string;
      };
      readonly key: string;
      readonly noProject: boolean;
      readonly orgName: string;
      readonly path: string;
      readonly project: {
        readonly name: string;
      } | null | undefined;
      readonly shownBy: ReadonlyArray<{
        readonly name: string;
      }>;
      readonly state: DirectoryState;
      readonly switchBackStepUp: {
        readonly action: string;
        readonly subject: string;
      } | null | undefined;
      readonly switchStepUp: {
        readonly action: string;
        readonly subject: string;
      } | null | undefined;
      readonly work: boolean;
    }>;
  };
};
export type DirectorySwitchQuery = {
  response: DirectorySwitchQuery$data;
  variables: DirectorySwitchQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "id",
  "storageKey": null
},
v1 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "key",
  "storageKey": null
},
v2 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "path",
  "storageKey": null
},
v3 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "orgName",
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
  "name": "noProject",
  "storageKey": null
},
v6 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "cards",
  "storageKey": null
},
v7 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "facts",
  "storageKey": null
},
v8 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "state",
  "storageKey": null
},
v9 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "configOrder",
  "storageKey": null
},
v10 = {
  "alias": null,
  "args": null,
  "kind": "ScalarField",
  "name": "name",
  "storageKey": null
},
v11 = [
  (v10/*:: as any*/)
],
v12 = [
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "action",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "subject",
    "storageKey": null
  }
],
v13 = {
  "alias": null,
  "args": null,
  "concreteType": "StepUpTarget",
  "kind": "LinkedField",
  "name": "importStepUp",
  "plural": false,
  "selections": (v12/*:: as any*/),
  "storageKey": null
},
v14 = {
  "alias": null,
  "args": null,
  "concreteType": "StepUpTarget",
  "kind": "LinkedField",
  "name": "switchStepUp",
  "plural": false,
  "selections": (v12/*:: as any*/),
  "storageKey": null
},
v15 = {
  "alias": null,
  "args": null,
  "concreteType": "StepUpTarget",
  "kind": "LinkedField",
  "name": "switchBackStepUp",
  "plural": false,
  "selections": (v12/*:: as any*/),
  "storageKey": null
},
v16 = [
  (v10/*:: as any*/),
  (v0/*:: as any*/)
];
return {
  "fragment": {
    "argumentDefinitions": [],
    "kind": "Fragment",
    "metadata": null,
    "name": "DirectorySwitchQuery",
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "DirectoryList",
        "kind": "LinkedField",
        "name": "memoryDirectories",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "MemoryDirectory",
            "kind": "LinkedField",
            "name": "items",
            "plural": true,
            "selections": [
              (v0/*:: as any*/),
              (v1/*:: as any*/),
              (v2/*:: as any*/),
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Project",
                "kind": "LinkedField",
                "name": "project",
                "plural": false,
                "selections": (v11/*:: as any*/),
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "concreteType": "Project",
                "kind": "LinkedField",
                "name": "shownBy",
                "plural": true,
                "selections": (v11/*:: as any*/),
                "storageKey": null
              },
              (v13/*:: as any*/),
              (v14/*:: as any*/),
              (v15/*:: as any*/)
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
    "argumentDefinitions": [],
    "kind": "Operation",
    "name": "DirectorySwitchQuery",
    "selections": [
      {
        "alias": null,
        "args": null,
        "concreteType": "DirectoryList",
        "kind": "LinkedField",
        "name": "memoryDirectories",
        "plural": false,
        "selections": [
          {
            "alias": null,
            "args": null,
            "concreteType": "MemoryDirectory",
            "kind": "LinkedField",
            "name": "items",
            "plural": true,
            "selections": [
              (v0/*:: as any*/),
              (v1/*:: as any*/),
              (v2/*:: as any*/),
              (v3/*:: as any*/),
              (v4/*:: as any*/),
              (v5/*:: as any*/),
              (v6/*:: as any*/),
              (v7/*:: as any*/),
              (v8/*:: as any*/),
              (v9/*:: as any*/),
              {
                "alias": null,
                "args": null,
                "concreteType": "Project",
                "kind": "LinkedField",
                "name": "project",
                "plural": false,
                "selections": (v16/*:: as any*/),
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "concreteType": "Project",
                "kind": "LinkedField",
                "name": "shownBy",
                "plural": true,
                "selections": (v16/*:: as any*/),
                "storageKey": null
              },
              (v13/*:: as any*/),
              (v14/*:: as any*/),
              (v15/*:: as any*/)
            ],
            "storageKey": null
          }
        ],
        "storageKey": null
      }
    ]
  },
  "params": {
    "cacheID": "304a58eaf6bd486a68451c499f8d47a2",
    "id": "40ff195832e4395b73477c3aa4b001b14b423f5637b6ba20236c50da7d161233",
    "metadata": {},
    "name": "DirectorySwitchQuery",
    "operationKind": "query",
    "text": "query DirectorySwitchQuery {\n  memoryDirectories {\n    items {\n      id\n      key\n      path\n      orgName\n      work\n      noProject\n      cards\n      facts\n      state\n      configOrder\n      project {\n        name\n        id\n      }\n      shownBy {\n        name\n        id\n      }\n      importStepUp {\n        action\n        subject\n      }\n      switchStepUp {\n        action\n        subject\n      }\n      switchBackStepUp {\n        action\n        subject\n      }\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "b83e77c2f2804e8b74868f2861850b95";

export default node;

/**
 * @generated SignedSource<<a917f3ce0232b7a3899c09f651f4067e>>
 * @relayHash a8e56ebeb4e7c8095623994791f2b099
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 181aadbd5bdb7b5392c796e7c210cf9b8c097027b2ddd26b84ed0700ed7311ce

import { ConcreteRequest } from 'relay-runtime';
export type DirectoryState = "NOT_IMPORTED" | "SHADOW" | "SWITCHED" | "SWITCHING" | "%future added value";
export type switchRunImportMutation$variables = {
  grant: string;
  id: string;
};
export type switchRunImportMutation$data = {
  readonly importDirectory: {
    readonly cards: number;
    readonly directory: {
      readonly id: string;
      readonly state: DirectoryState;
    };
    readonly facts: number;
    readonly linesLanded: number;
    readonly sourceLines: number;
  };
};
export type switchRunImportMutation = {
  response: switchRunImportMutation$data;
  variables: switchRunImportMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "grant"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "id"
},
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "grant",
        "variableName": "grant"
      },
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      }
    ],
    "concreteType": "ImportResult",
    "kind": "LinkedField",
    "name": "importDirectory",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "cards",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "facts",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "sourceLines",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "linesLanded",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "MemoryDirectory",
        "kind": "LinkedField",
        "name": "directory",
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
            "name": "state",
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
    "name": "switchRunImportMutation",
    "selections": (v2/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v1/*:: as any*/),
      (v0/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "switchRunImportMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "a8e56ebeb4e7c8095623994791f2b099",
    "id": "181aadbd5bdb7b5392c796e7c210cf9b8c097027b2ddd26b84ed0700ed7311ce",
    "metadata": {},
    "name": "switchRunImportMutation",
    "operationKind": "mutation",
    "text": "mutation switchRunImportMutation(\n  $id: ID!\n  $grant: String!\n) {\n  importDirectory(id: $id, grant: $grant) {\n    cards\n    facts\n    sourceLines\n    linesLanded\n    directory {\n      id\n      state\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "4e60894941937f5ffbb62bde8097a098";

export default node;

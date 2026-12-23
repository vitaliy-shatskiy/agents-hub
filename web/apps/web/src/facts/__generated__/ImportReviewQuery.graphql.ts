/**
 * @generated SignedSource<<ac096823653d6d3b580f9241a8ceea4c>>
 * @relayHash e0ec39f9d433768540e53d6ea5dcb575
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 435066768a3808c8c8e931c725585aefea0a3a9e23218dca8b3e2caf6ed6cbc0

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type ImportReviewQuery$variables = {
  scope: FactScopeInput;
};
export type ImportReviewQuery$data = {
  readonly importReview: {
    readonly directories: number;
    readonly linesLanded: number;
    readonly similar: ReadonlyArray<{
      readonly a: {
        readonly displayId: string;
        readonly id: string;
        readonly rowId: number;
        readonly text: string;
      };
      readonly b: {
        readonly displayId: string;
        readonly id: string;
        readonly rowId: number;
        readonly text: string;
      };
      readonly merge: {
        readonly action: string;
        readonly subject: string;
      };
      readonly score: number;
    }>;
    readonly similarCount: number;
    readonly sourceLines: number;
    readonly switched: number;
    readonly unresolved: ReadonlyArray<{
      readonly card: string;
      readonly detail: string;
      readonly kind: string;
      readonly line: number | null | undefined;
    }>;
    readonly unresolvedCount: number;
    readonly vectorsUsed: boolean;
  };
};
export type ImportReviewQuery = {
  response: ImportReviewQuery$data;
  variables: ImportReviewQuery$variables;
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
    "args": null,
    "kind": "ScalarField",
    "name": "id",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "rowId",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "displayId",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "text",
    "storageKey": null
  }
],
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "ImportReview",
    "kind": "LinkedField",
    "name": "importReview",
    "plural": false,
    "selections": [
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
        "kind": "ScalarField",
        "name": "unresolvedCount",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "UnresolvedItem",
        "kind": "LinkedField",
        "name": "unresolved",
        "plural": true,
        "selections": [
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
            "name": "card",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "line",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "detail",
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "similarCount",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "concreteType": "SimilarPairItem",
        "kind": "LinkedField",
        "name": "similar",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "score",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "StepUpTarget",
            "kind": "LinkedField",
            "name": "merge",
            "plural": false,
            "selections": [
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
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "a",
            "plural": false,
            "selections": (v1/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "Fact",
            "kind": "LinkedField",
            "name": "b",
            "plural": false,
            "selections": (v1/*:: as any*/),
            "storageKey": null
          }
        ],
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "vectorsUsed",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "switched",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "directories",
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
    "name": "ImportReviewQuery",
    "selections": (v2/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "ImportReviewQuery",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "e0ec39f9d433768540e53d6ea5dcb575",
    "id": "435066768a3808c8c8e931c725585aefea0a3a9e23218dca8b3e2caf6ed6cbc0",
    "metadata": {},
    "name": "ImportReviewQuery",
    "operationKind": "query",
    "text": "query ImportReviewQuery(\n  $scope: FactScopeInput!\n) {\n  importReview(scope: $scope) {\n    sourceLines\n    linesLanded\n    unresolvedCount\n    unresolved {\n      kind\n      card\n      line\n      detail\n    }\n    similarCount\n    similar {\n      score\n      merge {\n        action\n        subject\n      }\n      a {\n        id\n        rowId\n        displayId\n        text\n      }\n      b {\n        id\n        rowId\n        displayId\n        text\n      }\n    }\n    vectorsUsed\n    switched\n    directories\n  }\n}\n"
  }
};
})();

(node as any).hash = "25cbac4ab29da726f6da2a0ab7c44b6a";

export default node;

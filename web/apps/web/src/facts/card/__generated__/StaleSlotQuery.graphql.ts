/**
 * @generated SignedSource<<9267498a676d3a37d964af46723634a2>>
 * @relayHash 5efdd323a39e2c1e91b44ac4ea1f3a1b
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID d288f4a27875296d462ae663881a035531c3bb933f8e18b155e49c57c338d150

import { ConcreteRequest } from 'relay-runtime';
export type FactScopeInput = {
  org?: string | null | undefined;
  project?: string | null | undefined;
};
export type StaleSlotQuery$variables = {
  displayId: string;
  scope: FactScopeInput;
};
export type StaleSlotQuery$data = {
  readonly fact: {
    readonly id: string;
    readonly sourceChanges: ReadonlyArray<{
      readonly commits: ReadonlyArray<{
        readonly at: string;
        readonly author: string;
        readonly hash: string;
        readonly subject: string;
      }>;
      readonly commitsTotal: number;
      readonly diffCut: boolean;
      readonly diffLines: number;
      readonly hunks: ReadonlyArray<{
        readonly collapsed: boolean;
        readonly header: string;
        readonly lines: number;
        readonly matched: ReadonlyArray<string>;
        readonly position: number;
        readonly text: string;
      }>;
      readonly hunksTotal: number;
      readonly path: string;
      readonly problem: string | null | undefined;
      readonly repository: string | null | undefined;
      readonly since: string;
      readonly terms: ReadonlyArray<string>;
      readonly uncommitted: ReadonlyArray<{
        readonly collapsed: boolean;
        readonly header: string;
        readonly lines: number;
        readonly matched: ReadonlyArray<string>;
        readonly position: number;
        readonly text: string;
      }>;
    }>;
  } | null | undefined;
};
export type StaleSlotQuery = {
  response: StaleSlotQuery$data;
  variables: StaleSlotQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "displayId"
  },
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
    "name": "header",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "text",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "lines",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "matched",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "collapsed",
    "storageKey": null
  },
  {
    "alias": null,
    "args": null,
    "kind": "ScalarField",
    "name": "position",
    "storageKey": null
  }
],
v2 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "displayId",
        "variableName": "displayId"
      },
      {
        "kind": "Variable",
        "name": "scope",
        "variableName": "scope"
      }
    ],
    "concreteType": "Fact",
    "kind": "LinkedField",
    "name": "fact",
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
        "concreteType": "SourceChange",
        "kind": "LinkedField",
        "name": "sourceChanges",
        "plural": true,
        "selections": [
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "path",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "repository",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "since",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "SourceCommit",
            "kind": "LinkedField",
            "name": "commits",
            "plural": true,
            "selections": [
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "hash",
                "storageKey": null
              },
              {
                "alias": null,
                "args": null,
                "kind": "ScalarField",
                "name": "author",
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
                "name": "subject",
                "storageKey": null
              }
            ],
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "commitsTotal",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "DiffHunk",
            "kind": "LinkedField",
            "name": "hunks",
            "plural": true,
            "selections": (v1/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "concreteType": "DiffHunk",
            "kind": "LinkedField",
            "name": "uncommitted",
            "plural": true,
            "selections": (v1/*:: as any*/),
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "diffLines",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "hunksTotal",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "diffCut",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "terms",
            "storageKey": null
          },
          {
            "alias": null,
            "args": null,
            "kind": "ScalarField",
            "name": "problem",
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
    "name": "StaleSlotQuery",
    "selections": (v2/*:: as any*/),
    "type": "Query",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "StaleSlotQuery",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "5efdd323a39e2c1e91b44ac4ea1f3a1b",
    "id": "d288f4a27875296d462ae663881a035531c3bb933f8e18b155e49c57c338d150",
    "metadata": {},
    "name": "StaleSlotQuery",
    "operationKind": "query",
    "text": "query StaleSlotQuery(\n  $displayId: String!\n  $scope: FactScopeInput!\n) {\n  fact(displayId: $displayId, scope: $scope) {\n    id\n    sourceChanges {\n      path\n      repository\n      since\n      commits {\n        hash\n        author\n        at\n        subject\n      }\n      commitsTotal\n      hunks {\n        header\n        text\n        lines\n        matched\n        collapsed\n        position\n      }\n      uncommitted {\n        header\n        text\n        lines\n        matched\n        collapsed\n        position\n      }\n      diffLines\n      hunksTotal\n      diffCut\n      terms\n      problem\n    }\n  }\n}\n"
  }
};
})();

(node as any).hash = "fcf30ca12b7de508090fa8de8569ed9f";

export default node;

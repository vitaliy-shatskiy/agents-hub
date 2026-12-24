/**
 * @generated SignedSource<<e3bba793515a01eabdd92b578529b589>>
 * @relayHash 4c735101f2ddba96376b64ee5f35fbde
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 58efd0e2415e6c2aa0da3c5e80057b0a4e69155ba6fcaa6ccde57a48f98ac3a2

import { ConcreteRequest } from 'relay-runtime';
export type OrgScope = "ALL" | "PERSONAL" | "WORK" | "%future added value";
export type TaskTreeCountsQuery$variables = {
  org: OrgScope;
  projects?: ReadonlyArray<string> | null | undefined;
};
export type TaskTreeCountsQuery$data = {
  readonly viewCounts: ReadonlyArray<{
    readonly count: number;
    readonly view: string;
  }>;
  readonly waitingForMe: {
    readonly totalCount: number;
  };
};
export type TaskTreeCountsQuery = {
  response: TaskTreeCountsQuery$data;
  variables: TaskTreeCountsQuery$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "org"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "projects"
},
v2 = {
  "kind": "Variable",
  "name": "org",
  "variableName": "org"
},
v3 = {
  "kind": "Variable",
  "name": "projects",
  "variableName": "projects"
},
v4 = [
  {
    "alias": null,
    "args": [
      (v2/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "concreteType": "ViewCount",
    "kind": "LinkedField",
    "name": "viewCounts",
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
        "name": "count",
        "storageKey": null
      }
    ],
    "storageKey": null
  },
  {
    "alias": null,
    "args": [
      {
        "kind": "Literal",
        "name": "first",
        "value": 1
      },
      (v2/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "concreteType": "WaitingConnection",
    "kind": "LinkedField",
    "name": "waitingForMe",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "totalCount",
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
    "name": "TaskTreeCountsQuery",
    "selections": (v4/*:: as any*/),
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
    "name": "TaskTreeCountsQuery",
    "selections": (v4/*:: as any*/)
  },
  "params": {
    "cacheID": "4c735101f2ddba96376b64ee5f35fbde",
    "id": "58efd0e2415e6c2aa0da3c5e80057b0a4e69155ba6fcaa6ccde57a48f98ac3a2",
    "metadata": {},
    "name": "TaskTreeCountsQuery",
    "operationKind": "query",
    "text": "query TaskTreeCountsQuery(\n  $projects: [String!]\n  $org: OrgScope!\n) {\n  viewCounts(projects: $projects, org: $org) {\n    view\n    count\n  }\n  waitingForMe(projects: $projects, org: $org, first: 1) {\n    totalCount\n  }\n}\n"
  }
};
})();

(node as any).hash = "24a167428f7bf549aff94ad31873e3ff";

export default node;

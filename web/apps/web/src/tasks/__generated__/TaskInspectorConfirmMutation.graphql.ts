/**
 * @generated SignedSource<<f1f60fb5ee61dbd371954e697c26ebc6>>
 * @relayHash 5432375d280592f4f57b2b42c208a537
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 653d5b5be3be4109216eaafdd620454a7d6a611f5b288aacc0a412563781cd3d

import { ConcreteRequest } from 'relay-runtime';
export type TaskInspectorConfirmMutation$variables = {
  id: string;
};
export type TaskInspectorConfirmMutation$data = {
  readonly confirmProject: {
    readonly colourSlot: number | null | undefined;
    readonly confirmed: boolean;
    readonly id: string;
    readonly key: string;
    readonly name: string;
    readonly work: boolean;
  };
};
export type TaskInspectorConfirmMutation = {
  response: TaskInspectorConfirmMutation$data;
  variables: TaskInspectorConfirmMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = [
  {
    "defaultValue": null,
    "kind": "LocalArgument",
    "name": "id"
  }
],
v1 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      }
    ],
    "concreteType": "Project",
    "kind": "LinkedField",
    "name": "confirmProject",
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
];
return {
  "fragment": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Fragment",
    "metadata": null,
    "name": "TaskInspectorConfirmMutation",
    "selections": (v1/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": (v0/*:: as any*/),
    "kind": "Operation",
    "name": "TaskInspectorConfirmMutation",
    "selections": (v1/*:: as any*/)
  },
  "params": {
    "cacheID": "5432375d280592f4f57b2b42c208a537",
    "id": "653d5b5be3be4109216eaafdd620454a7d6a611f5b288aacc0a412563781cd3d",
    "metadata": {},
    "name": "TaskInspectorConfirmMutation",
    "operationKind": "mutation",
    "text": "mutation TaskInspectorConfirmMutation(\n  $id: ID!\n) {\n  confirmProject(id: $id) {\n    id\n    key\n    name\n    colourSlot\n    work\n    confirmed\n  }\n}\n"
  }
};
})();

(node as any).hash = "a0ec7b424d2bf56386a3799161e74dcb";

export default node;

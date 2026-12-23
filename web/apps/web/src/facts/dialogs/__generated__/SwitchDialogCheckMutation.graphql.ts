/**
 * @generated SignedSource<<720aedcdfd214126be7892ed355122d4>>
 * @relayHash 53181eff975875dc743ff18cb41eab5a
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 322e565ec191d02a10ac16031773719970dff17117e1657f7b849a02389ece37

import { ConcreteRequest } from 'relay-runtime';
export type SwitchDialogCheckMutation$variables = {
  back: boolean;
  id: string;
};
export type SwitchDialogCheckMutation$data = {
  readonly checkSwitch: {
    readonly cardFileCount: number;
    readonly cardFiles: ReadonlyArray<string>;
    readonly ready: boolean;
    readonly reasons: ReadonlyArray<string>;
    readonly workBeforePersonal: boolean;
  };
};
export type SwitchDialogCheckMutation = {
  response: SwitchDialogCheckMutation$data;
  variables: SwitchDialogCheckMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "back"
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
        "name": "back",
        "variableName": "back"
      },
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      }
    ],
    "concreteType": "SwitchCheck",
    "kind": "LinkedField",
    "name": "checkSwitch",
    "plural": false,
    "selections": [
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "ready",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "reasons",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "cardFiles",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "cardFileCount",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "workBeforePersonal",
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
    "name": "SwitchDialogCheckMutation",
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
    "name": "SwitchDialogCheckMutation",
    "selections": (v2/*:: as any*/)
  },
  "params": {
    "cacheID": "53181eff975875dc743ff18cb41eab5a",
    "id": "322e565ec191d02a10ac16031773719970dff17117e1657f7b849a02389ece37",
    "metadata": {},
    "name": "SwitchDialogCheckMutation",
    "operationKind": "mutation",
    "text": "mutation SwitchDialogCheckMutation(\n  $id: ID!\n  $back: Boolean!\n) {\n  checkSwitch(id: $id, back: $back) {\n    ready\n    reasons\n    cardFiles\n    cardFileCount\n    workBeforePersonal\n  }\n}\n"
  }
};
})();

(node as any).hash = "0828fbe441620094a91d88034bade612";

export default node;

/**
 * @generated SignedSource<<4eba07696d1e85e08a1882acd14306ca>>
 * @relayHash a83cf4bfb3534e35a31f20e9e0bf11a5
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

// @relayRequestID 8ccefb93ed3625df145440021a0bc5146dbfeb8dc2f40e5f52fd84336576ae9d

import { ConcreteRequest } from 'relay-runtime';
export type AnswerOutcome = "DONE" | "DROP" | "OPEN" | "%future added value";
export type TaskStatus = "BLOCKED" | "DEFERRED" | "DONE" | "DROPPED" | "IN_PROGRESS" | "OPEN" | "WAITING" | "WATCH" | "%future added value";
export type AnswerDialogMutation$variables = {
  id: string;
  note: string;
  outcome: AnswerOutcome;
  revision: number;
};
export type AnswerDialogMutation$data = {
  readonly answerWaiting: {
    readonly id: string;
    readonly labels: ReadonlyArray<string>;
    readonly revision: number;
    readonly status: TaskStatus;
    readonly waitingForOwner: boolean;
  };
};
export type AnswerDialogMutation = {
  response: AnswerDialogMutation$data;
  variables: AnswerDialogMutation$variables;
};

const node: ConcreteRequest = (function(){
var v0 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "id"
},
v1 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "note"
},
v2 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "outcome"
},
v3 = {
  "defaultValue": null,
  "kind": "LocalArgument",
  "name": "revision"
},
v4 = [
  {
    "alias": null,
    "args": [
      {
        "kind": "Variable",
        "name": "id",
        "variableName": "id"
      },
      {
        "kind": "Variable",
        "name": "note",
        "variableName": "note"
      },
      {
        "kind": "Variable",
        "name": "outcome",
        "variableName": "outcome"
      },
      {
        "kind": "Variable",
        "name": "revision",
        "variableName": "revision"
      }
    ],
    "concreteType": "Task",
    "kind": "LinkedField",
    "name": "answerWaiting",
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
        "name": "status",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "labels",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "waitingForOwner",
        "storageKey": null
      },
      {
        "alias": null,
        "args": null,
        "kind": "ScalarField",
        "name": "revision",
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
      (v2/*:: as any*/),
      (v3/*:: as any*/)
    ],
    "kind": "Fragment",
    "metadata": null,
    "name": "AnswerDialogMutation",
    "selections": (v4/*:: as any*/),
    "type": "Mutation",
    "abstractKey": null
  },
  "kind": "Request",
  "operation": {
    "argumentDefinitions": [
      (v0/*:: as any*/),
      (v3/*:: as any*/),
      (v1/*:: as any*/),
      (v2/*:: as any*/)
    ],
    "kind": "Operation",
    "name": "AnswerDialogMutation",
    "selections": (v4/*:: as any*/)
  },
  "params": {
    "cacheID": "a83cf4bfb3534e35a31f20e9e0bf11a5",
    "id": "8ccefb93ed3625df145440021a0bc5146dbfeb8dc2f40e5f52fd84336576ae9d",
    "metadata": {},
    "name": "AnswerDialogMutation",
    "operationKind": "mutation",
    "text": "mutation AnswerDialogMutation(\n  $id: ID!\n  $revision: Long!\n  $note: String!\n  $outcome: AnswerOutcome!\n) {\n  answerWaiting(id: $id, revision: $revision, note: $note, outcome: $outcome) {\n    id\n    status\n    labels\n    waitingForOwner\n    revision\n  }\n}\n"
  }
};
})();

(node as any).hash = "da11bc1e7ec2bfe882e52a70b95520f3";

export default node;

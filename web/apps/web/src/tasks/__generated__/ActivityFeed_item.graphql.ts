/**
 * @generated SignedSource<<5abbc15a6ed7c15120260ab7714ef76f>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderInlineDataFragment } from 'relay-runtime';
import { FragmentRefs } from "relay-runtime";
export type ActivityFeed_item$data = {
  readonly entry: {
    readonly by: {
      readonly agent: string | null | undefined;
      readonly at: string;
      readonly session: string | null | undefined;
    };
    readonly cause: string | null | undefined;
    readonly changes: ReadonlyArray<{
      readonly field: string;
      readonly from: string | null | undefined;
      readonly to: string | null | undefined;
    }>;
    readonly kind: string;
    readonly op: string;
    readonly seq: number;
    readonly text: string | null | undefined;
  };
  readonly id: string;
  readonly taskDisplayId: string | null | undefined;
  readonly " $fragmentType": "ActivityFeed_item";
};
export type ActivityFeed_item$key = {
  readonly " $data"?: ActivityFeed_item$data;
  readonly " $fragmentSpreads": FragmentRefs<"ActivityFeed_item">;
};

const node: ReaderInlineDataFragment = {
  "kind": "InlineDataFragment",
  "name": "ActivityFeed_item"
};

(node as any).hash = "c3f67100f89c1e756ddd0e7ce2abfeed";

export default node;

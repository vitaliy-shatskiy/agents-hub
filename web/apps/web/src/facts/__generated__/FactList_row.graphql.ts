/**
 * @generated SignedSource<<c8dd1fea91f8e96f6df71d692bc8a900>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderInlineDataFragment } from 'relay-runtime';
export type CardOwner = "FILE" | "HUB" | "NONE" | "%future added value";
export type FactType = "FEEDBACK" | "PROJECT" | "REFERENCE" | "USER" | "%future added value";
export type Freshness = "CHECK" | "FRESH" | "RETIRED" | "%future added value";
import { FragmentRefs } from "relay-runtime";
export type FactList_row$data = {
  readonly cardCount: number;
  readonly cards: ReadonlyArray<{
    readonly id: string;
    readonly slug: string;
  }>;
  readonly checkId: string | null | undefined;
  readonly conflict: {
    readonly id: string;
  } | null | undefined;
  readonly displayId: string;
  readonly fileOwnedPath: string | null | undefined;
  readonly freshness: Freshness;
  readonly id: string;
  readonly kind: string | null | undefined;
  readonly needsCheck: boolean;
  readonly orgName: string;
  readonly owner: CardOwner;
  readonly project: {
    readonly colourSlot: number | null | undefined;
    readonly confirmed: boolean;
    readonly key: string;
    readonly name: string;
    readonly work: boolean;
  } | null | undefined;
  readonly revision: number;
  readonly source: {
    readonly kind: string;
    readonly ref: string | null | undefined;
  };
  readonly staleReasons: ReadonlyArray<string>;
  readonly text: string;
  readonly type: FactType;
  readonly verifiedAt: string | null | undefined;
  readonly work: boolean;
  readonly " $fragmentType": "FactList_row";
};
export type FactList_row$key = {
  readonly " $data"?: FactList_row$data;
  readonly " $fragmentSpreads": FragmentRefs<"FactList_row">;
};

const node: ReaderInlineDataFragment = {
  "kind": "InlineDataFragment",
  "name": "FactList_row"
};

(node as any).hash = "acf2b4a5f5825a461ce2dde2a60fbda2";

export default node;

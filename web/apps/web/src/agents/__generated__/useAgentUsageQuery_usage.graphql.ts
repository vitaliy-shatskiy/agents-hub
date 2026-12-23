/**
 * @generated SignedSource<<32fa49a2140f1530ba0a721cc299c068>>
 * @lightSyntaxTransform
 */

/* tslint:disable */
/* eslint-disable */
// @ts-nocheck

import { ReaderInlineDataFragment } from 'relay-runtime';
export type AgentUsageState = "MISSING" | "OK" | "STALE" | "UNREADABLE" | "%future added value";
import { FragmentRefs } from "relay-runtime";
export type useAgentUsageQuery_usage$data = {
  readonly ageSeconds: number | null | undefined;
  readonly credits: ReadonlyArray<{
    readonly account: string;
    readonly expires: string | null | undefined;
    readonly grantUsd: number;
    readonly granted: string | null | undefined;
    readonly leftUsdEstimate: number;
    readonly paceUsdPerDayNeeded: number | null | undefined;
    readonly spentUsd: number;
  }>;
  readonly down: ReadonlyArray<{
    readonly class: string;
    readonly lastSeen: string | null | undefined;
    readonly reason: string;
  }>;
  readonly error: string | null | undefined;
  readonly generated: string | null | undefined;
  readonly quotas: ReadonlyArray<{
    readonly limitToday: number | null | undefined;
    readonly pool: string;
    readonly spent: boolean | null | undefined;
    readonly usedToday: number | null | undefined;
  }>;
  readonly runs: ReadonlyArray<{
    readonly class: string;
    readonly costEstimated: boolean;
    readonly costUsd: number;
    readonly effort: string | null | undefined;
    readonly harness: string | null | undefined;
    readonly model: string | null | undefined;
    readonly project: string | null | undefined;
    readonly seconds: number | null | undefined;
    readonly status: string;
    readonly tokens: {
      readonly cacheRead: number;
      readonly cacheWrite: number;
      readonly in: number;
      readonly out: number;
    } | null | undefined;
    readonly ts: string | null | undefined;
  }>;
  readonly sources: ReadonlyArray<{
    readonly error: string | null | undefined;
    readonly name: string;
    readonly ok: boolean;
    readonly rows: number;
    readonly skipped: number | null | undefined;
  }>;
  readonly state: AgentUsageState;
  readonly " $fragmentType": "useAgentUsageQuery_usage";
};
export type useAgentUsageQuery_usage$key = {
  readonly " $data"?: useAgentUsageQuery_usage$data;
  readonly " $fragmentSpreads": FragmentRefs<"useAgentUsageQuery_usage">;
};

const node: ReaderInlineDataFragment = {
  "kind": "InlineDataFragment",
  "name": "useAgentUsageQuery_usage"
};

(node as any).hash = "84eceb089512ad2cff5ab33b846cb028";

export default node;

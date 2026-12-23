import { graphql } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { Provenance, type ProvenanceProps } from "../../ui/Note";
import type { ProvenanceStripQuery } from "./__generated__/ProvenanceStripQuery.graphql";
import { useTaskRead } from "./useTaskRead";
import { provenanceOf } from "./writes";
import { shortSession } from "../ActivityFeed";

/** The whole id does not fit the inspector's value column. */
const short = (p: ProvenanceProps): ProvenanceProps => ({ ...p, session: p.session ? shortSession(p.session) : p.session, sessionFull: p.session });

const query = graphql`
  query ProvenanceStripQuery($code: String!) {
    task(displayId: $code) {
      rowId
      stats {
        created {
          at
          agent
          session
          account
          model
        }
        lastChange {
          at
          agent
          session
          account
          model
        }
        versions
        agentTokens
      }
    }
  }
`;

export function ProvenanceStrip({ code }: { code: string }) {
  const data = useTaskRead<ProvenanceStripQuery>(query, { code });
  if (data === null) return <p className="ah-inspector__section ah-secondary">{t("tasksCard.prov.failed")}</p>;
  const stats = data?.task?.stats;
  if (!stats) return null;
  return (
    <section className="ah-inspector__section" aria-label={t("tasksCard.prov.title")}>
      <h4>{t("tasksCard.prov.title")}</h4>
      <dl className="ah-props">
        <dt>{t("tasksCard.prov.created")}</dt>
        <dd>
          <Provenance {...short(provenanceOf(stats.created))} />
        </dd>
        <dt>{t("tasksCard.prov.lastChange")}</dt>
        <dd>
          <Provenance {...short(provenanceOf(stats.lastChange))} />
        </dd>
        <dt>{t("tasksCard.prov.revision")}</dt>
        <dd className="ah-mono">{stats.versions}</dd>
        <dt>{t("tasksCard.prov.agentTokens")}</dt>
        <dd className="ah-mono">{stats.agentTokens}</dd>
      </dl>
    </section>
  );
}

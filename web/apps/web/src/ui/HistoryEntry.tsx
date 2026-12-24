import { useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";
import { Button } from "./Button";
import { Chip } from "./Chip";
import { CodeLines } from "./CodeLines";
import { unifiedDiff } from "./lineDiff";
import { Provenance, type ProvenanceProps } from "./Note";

export interface HistoryChange {
  field: string;
  from?: string | null;
  to?: string | null;
  note?: string;
  diff?: { from: string; to: string };
}

function Change({ c }: { c: HistoryChange }) {
  const [open, setOpen] = useState(false);
  return (
    <li className="ah-hist__change">
      <span className="ah-hist__field">{c.field}</span>
      {c.from != null && <span className="ah-hist__from">{c.from}</span>}
      {c.from != null && c.to != null && <Icon name="arrow-right" size={12} label={t("uiRecord.hist.changedTo")} />}
      {c.to != null && <span className="ah-hist__to">{c.to}</span>}
      {c.note && <span className="ah-hist__note">{c.note}</span>}
      {c.diff && (
        <button type="button" className="ah-link" aria-expanded={open} onClick={() => setOpen(!open)}>
          {open ? t("uiRecord.hist.hideDiff") : t("uiRecord.hist.showDiff")}
        </button>
      )}
      {c.diff && open && <CodeLines className="ah-hist__diff" label={c.field} lines={unifiedDiff(c.diff.from, c.diff.to)} numbers={false} wrap />}
    </li>
  );
}

export function HistoryEntry({ at, by, changes, current, selected, onViewAsOf }: { at: string; by: ProvenanceProps; changes: HistoryChange[]; current?: boolean; selected?: boolean; onViewAsOf?: () => void }) {
  return (
    <li className={cx("ah-hist", selected && "ah-hist--selected")} aria-current={selected ? "true" : undefined}>
      <div className="ah-hist__head">
        <time className="ah-hist__at">{at}</time>
        {current && <Chip icon={false}>{t("uiRecord.hist.current")}</Chip>}
        <Provenance {...by} />
        {onViewAsOf && !current && (
          <Button small variant="ghost" className="ah-hist__view" pressed={!!selected} tip={selected ? t("uiRecord.hist.viewingTip") : undefined} onClick={onViewAsOf}>
            {selected ? t("uiRecord.hist.viewing") : t("uiRecord.hist.view")}
          </Button>
        )}
      </div>
      <ul className="ah-hist__changes">
        {changes.map((c, i) => (
          <Change key={i} c={c} />
        ))}
      </ul>
    </li>
  );
}

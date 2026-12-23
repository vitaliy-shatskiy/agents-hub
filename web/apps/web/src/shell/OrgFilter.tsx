import { t } from "@agentshub/core/i18n/t";
import type { OrgScope } from "@agentshub/core/tasks/filter";
import { SegmentedControl } from "../ui/SegmentedControl";

export function OrgFilter(p: { value: OrgScope; onChange: (v: OrgScope) => void }) {
  return (
    <SegmentedControl<OrgScope>
      label={t("shell.org.label")}
      items={[
        { id: "all", label: t("shell.org.all") },
        { id: "personal", label: t("shell.org.personal") },
        { id: "work", label: t("shell.org.work"), icon: "briefcase" },
      ]}
      value={p.value}
      onChange={p.onChange}
    />
  );
}

import { t } from "@agentshub/core/i18n/t";
import { formatTime } from "@agentshub/core/format/dates";
import { Banner } from "../ui/ui";

export function ConnectionBanner({ loadedAt, onRetry }: { loadedAt: Date; onRetry: () => void }) {
  return (
    <Banner tone="error" window actions={[{ label: t("common.retry"), onClick: onRetry }]}>
      {t("banner.unreachable", { time: formatTime(loadedAt) })}
    </Banner>
  );
}

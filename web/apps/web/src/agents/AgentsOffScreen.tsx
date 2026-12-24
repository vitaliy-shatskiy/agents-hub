import { t } from "@agentshub/core/i18n/t";
import type { ScreenProps } from "../shell/screen";
import { EmptyState } from "../ui/EmptyState";
import { CommandBlock } from "../ui/ui";

/** /agents on a hub with no usage snapshot configured: the place is hidden there, its address says what is missing. */
export function AgentsOffScreen({ children }: ScreenProps) {
  return children({
    main: (
      <section className="ah-island min-w-0 flex-1" aria-labelledby="agents-title">
        <header className="ah-island__header ah-island__header--ruled">
          <h2 className="ah-island__title" id="agents-title">
            {t("agents.title")}
          </h2>
        </header>
        <div className="ah-island__body">
          <EmptyState icon="agents" title={t("agents.off.title")} actions={<CommandBlock command={t("agents.off.command")} />}>
            {t("agents.off.text")}
          </EmptyState>
        </div>
      </section>
    ),
  });
}

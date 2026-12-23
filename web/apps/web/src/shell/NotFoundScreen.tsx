import { t } from "@agentshub/core/i18n/t";
import { location$, navigate, places } from "../routes";
import { useStore } from "../state";
import { Button } from "../ui/Button";
import { EmptyState } from "../ui/EmptyState";
import type { ScreenProps } from "./screen";

/** An address no screen has, inside the shell, so the places and the search stay at hand. */
export function NotFoundScreen({ children }: ScreenProps) {
  const address = useStore(location$);
  return children({
    main: (
      <section className="ah-island min-w-0 flex-1" aria-label={t("notFound.label")}>
        <div className="ah-island__body">
          <EmptyState
            icon="help"
            title={t("notFound.title")}
            actions={
              <Button variant="primary" onClick={() => navigate(places[0].path)}>
                {t("notFound.back")}
              </Button>
            }
          >
            <span className="ah-mono break-all">{address}</span>
          </EmptyState>
        </div>
      </section>
    ),
  });
}

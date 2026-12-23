import { t } from "@agentshub/core/i18n/t";
import { navigate } from "../routes";
import { CommandBlock, Gate } from "../ui/ui";

const reasons = {
  "no-site-user": { title: "linkRefused.noUser.title", text: "linkRefused.noUser.text", command: "aghub site enroll" },
  "link-used-or-expired": { title: "linkRefused.gone.title", text: "linkRefused.gone.text", command: "aghub site signin-link" },
} as const;

type Refusal = keyof typeof reasons;

/** The reason the hub put into this page when it refused the link (SiteHosting.Links.cs); null for any other page. */
export function linkRefusal(): Refusal | null {
  const reason = document.querySelector<HTMLMetaElement>('meta[name="signin-link-refused"]')?.content;
  return reason !== undefined && Object.hasOwn(reasons, reason) ? (reason as Refusal) : null;
}

/** /signin-link, answered 409 or 410: a read-only link that opened no session. */
export function LinkRefusedPage({ reason }: { reason: Refusal }) {
  const { title, text, command } = reasons[reason];
  return (
    <Gate title={t(title)} host={window.location.host}>
      <p className="m-0">{t(text)}</p>
      <CommandBlock command={command} />
      <div className="ah-gate__actions">
        <button type="button" className="ah-btn ah-btn--primary" onClick={() => navigate("/signin")}>
          <span className="ah-btn__label">{t("linkRefused.signIn")}</span>
        </button>
      </div>
    </Gate>
  );
}

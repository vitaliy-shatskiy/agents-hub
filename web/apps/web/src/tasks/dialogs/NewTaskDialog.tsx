import { useEffect, useId, useRef, useState } from "react";
import { graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import type { Priority as PriorityValue, Size } from "@agentshub/core/tasks/vocab";
import { useStore } from "../../state";
import { projectList } from "../../shell/ProjectSwitcher";
import { toast } from "../../shell/toasts";
import { Dialog } from "../../ui/Dialog";
import { Icon, InlineStatus } from "../../ui/ui";
import { commit, reasonOf } from "../BulkBar";
import type { NewTaskDialogMutation } from "./__generated__/NewTaskDialogMutation.graphql";

const createMutation = graphql`
  mutation NewTaskDialogMutation($input: CreateTaskInput!, $key: String!) {
    createTask(input: $input, key: $key) {
      id
      displayId
    }
  }
`;

const priorities: readonly PriorityValue[] = ["P0", "P1", "P2", "P3", "P4"];
const sizes: readonly Size[] = ["XS", "S", "M", "L"];
// The hub refuses these without acceptance criteria; the dialog says so before Create.
const needsAcceptance: ReadonlySet<PriorityValue> = new Set(["P0", "P1"]);

export interface NewTaskDialogProps {
  open: boolean;
  onClose: () => void;
  project: string | null;
}

/** The key stays the same for a resend of the same input, so a retry after a failed answer never creates twice. */
export function NewTaskDialog({ open, onClose, project }: NewTaskDialogProps) {
  const env = useRelayEnvironment();
  const projects = useStore(projectList)?.items ?? [];
  const [key, setKey] = useState("");
  const [title, setTitle] = useState("");
  const [type, setType] = useState("");
  const [priority, setPriority] = useState<PriorityValue>("P2");
  const [size, setSize] = useState<Size | "">("");
  const [description, setDescription] = useState("");
  const [acceptance, setAcceptance] = useState("");
  const [note, setNote] = useState<string | null>(null);
  const [tried, setTried] = useState(false);
  const [busy, setBusy] = useState(false);
  // One idempotency key per opening: every press of Create in it is the same create.
  const idem = useRef("");
  const ids = { project: useId(), title: useId(), type: useId(), priority: useId(), size: useId(), description: useId(), acceptance: useId(), acceptanceWhy: useId() };

  useEffect(() => {
    if (!open) return;
    setKey(project ?? projects[0]?.key ?? "");
    setTitle("");
    setType("");
    setPriority("P2");
    setSize("");
    setDescription("");
    setAcceptance("");
    setNote(null);
    setTried(false);
    idem.current = crypto.randomUUID();
  }, [open]);

  const acceptanceRequired = needsAcceptance.has(priority);
  const noAcceptance = acceptanceRequired && acceptance.trim() === "";
  const acceptanceWhy = noAcceptance ? t("tasksList.new.needAcceptance", { priority }) : undefined;

  const press = async () => {
    setTried(true);
    if (!key || title.trim() === "" || noAcceptance || busy) return;
    const input = {
      project: key,
      title: title.trim(),
      type: type.trim() || null,
      priority,
      size: size || null,
      description: description.trim() || null,
      acceptance: acceptance.trim() || null,
    };
    setBusy(true);
    setNote(null);
    try {
      const r = await commit<NewTaskDialogMutation>(env, createMutation, { input: input, key: idem.current });
      toast({ tone: "success", title: t("tasksList.new.createdTitle"), text: t("tasksList.new.created", { code: r.createTask.displayId }) });
      onClose();
    } catch (e) {
      setNote(t("tasksList.new.failed", { reason: reasonOf(e) }));
    } finally {
      setBusy(false);
    }
  };

  const noTitle = tried && title.trim() === "";
  return (
    <Dialog title={t("tasksList.new.title")} open={open} onClose={onClose} primary={{ label: t("tasksList.new.create"), onPress: () => void press(), disabled: busy || noAcceptance, tip: acceptanceWhy }}>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.project}>
          {t("tasksList.new.project")}
        </label>
        <div className="ah-select">
          <select id={ids.project} className="ah-select__el" value={key} onChange={(e) => setKey(e.target.value)} aria-invalid={tried && !key}>
            {projects.map((p) => (
              <option key={p.key} value={p.key}>
                {p.name}
              </option>
            ))}
          </select>
          <Icon name="chevron-down" size={12} />
        </div>
        {tried && !key && <div className="ah-field__msg ah-field__msg--error">{t("tasksList.new.needProject")}</div>}
      </div>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.title}>
          {t("tasksList.new.name")}
        </label>
        <div className={noTitle ? "ah-input ah-input--invalid" : "ah-input"}>
          <input
            id={ids.title}
            className="ah-input__el"
            value={title}
            autoFocus
            aria-invalid={noTitle}
            onChange={(e) => setTitle(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") {
                e.preventDefault();
                void press();
              }
            }}
          />
        </div>
        {noTitle && <div className="ah-field__msg ah-field__msg--error">{t("tasksList.new.needTitle")}</div>}
      </div>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.type}>
          {t("tasksList.new.type")}
        </label>
        <div className="ah-input">
          <input id={ids.type} className="ah-input__el ah-mono" value={type} onChange={(e) => setType(e.target.value)} />
        </div>
      </div>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.priority}>
          {t("tasksList.new.priority")}
        </label>
        <div className="ah-select">
          <select id={ids.priority} className="ah-select__el" value={priority} onChange={(e) => setPriority(e.target.value as PriorityValue)}>
            {priorities.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
          <Icon name="chevron-down" size={12} />
        </div>
      </div>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.size}>
          {t("tasksList.new.size")}
        </label>
        <div className="ah-select">
          <select id={ids.size} className="ah-select__el" value={size} onChange={(e) => setSize(e.target.value as Size | "")}>
            <option value="">{t("tasksList.new.noSize")}</option>
            {sizes.map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>
          <Icon name="chevron-down" size={12} />
        </div>
      </div>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.description}>
          {t("tasksList.new.description")}
        </label>
        <textarea id={ids.description} className="ah-textarea" rows={4} value={description} onChange={(e) => setDescription(e.target.value)} />
      </div>
      <div className="ah-field">
        <label className="ah-field__label" htmlFor={ids.acceptance}>
          {t(acceptanceRequired ? "tasksList.new.acceptance" : "tasksList.new.acceptanceOptional")}
        </label>
        <textarea
          id={ids.acceptance}
          className="ah-textarea"
          rows={3}
          placeholder={t("tasksList.new.acceptancePlaceholder")}
          aria-describedby={acceptanceWhy ? ids.acceptanceWhy : undefined}
          value={acceptance}
          onChange={(e) => setAcceptance(e.target.value)}
        />
        {acceptanceWhy && (
          <div id={ids.acceptanceWhy} className="ah-field__msg">
            {acceptanceWhy}
          </div>
        )}
      </div>
      {note && <InlineStatus tone="error">{note}</InlineStatus>}
    </Dialog>
  );
}

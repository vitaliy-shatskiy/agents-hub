import { cx } from "./ui";

export function ProgressBar({ value, label, valueText, inline }: { value?: number; label: string; valueText?: string; inline?: boolean }) {
  const determinate = value !== undefined;
  const percent = determinate ? Math.round(Math.max(0, Math.min(1, value)) * 100) : null;
  const text = valueText ?? (percent === null ? null : `${percent}%`);
  return (
    <div className={cx("ah-progress", inline && "ah-progress--inline", !determinate && "ah-progress--indeterminate")}>
      <div className="ah-progress__head">
        <span>{label}</span>
        {text !== null && <span className="ah-progress__value">{text}</span>}
      </div>
      <div className="ah-progress__track" role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent ?? undefined} aria-valuetext={text ?? undefined}>
        <div className="ah-progress__fill" style={percent === null ? undefined : { width: `${percent}%` }} />
      </div>
    </div>
  );
}

import type { Box, Id, Tone } from "@agentshub/core/layout/types";
import { Icon, cx } from "../ui";
import type { IconName } from "@agentshub/core/icons";

export interface EdgeLabelProps {
  /** Its width is the measured one: the text never leaves it. */
  box: Box;
  text: string;
  icon?: IconName;
  tone: Tone;
  line?: Id;
  /** A plate with a tooltip takes a tab stop, so the keyboard reaches it. */
  tip?: string;
}

/** Placed on whole pixels with no transform, so the text stays crisp. */
export function EdgeLabel({ box, text, icon, tone, line, tip }: EdgeLabelProps) {
  return (
    <span
      className={cx("ah-edge-label ah-edge-label--abs", tone === "selected" && "ah-edge-label--selected", tone === "dimmed" && "ah-edge-label--dimmed")}
      data-label={line}
      title={tip}
      tabIndex={tip === undefined ? undefined : 0}
      style={{ left: box.x, top: box.y, width: box.w, height: box.h, whiteSpace: "nowrap" }}
    >
      {icon && <Icon name={icon} size={12} />}
      {text}
    </span>
  );
}

import type { IconName } from "@agentshub/core/icons";
import type { Box, Id } from "@agentshub/core/layout/types";
import { Icon, cx } from "../ui";

export interface DiagramGroupProps {
  box: Box;
  titleBox: Box;
  title: string;
  icon?: IconName;
  count: number;
  tail?: string;
  /** The name is cut at its end, the count never; never under 72 px. */
  titleWidth?: number;
  dimmed?: boolean;
  id?: Id;
}

export const titleMin = 72;

export function DiagramGroup({ box, titleBox, title, icon, count, tail, titleWidth, dimmed, id }: DiagramGroupProps) {
  return (
    <div className={cx("ah-group ah-group--abs", dimmed && "ah-group--dimmed")} role="group" aria-label={title} data-group={id} style={{ left: box.x, top: box.y, width: box.w, height: box.h }}>
      {/* The frame's 1 px border sits between its edge and the plate's origin. */}
      <span
        className={cx("ah-group__title", titleWidth !== undefined && "ah-group__title--cut")}
        title={titleWidth !== undefined ? `${title} ${tail || count}` : undefined}
        style={{ left: titleBox.x - box.x - 1, top: titleBox.y - box.y - 1, height: titleBox.h, maxWidth: titleWidth !== undefined ? Math.max(titleMin, titleWidth) : titleBox.w, overflow: "hidden" }}
      >
        {icon && <Icon name={icon} />}
        <span className="ah-group__name">{title}</span>
        <span className="ah-mono" style={{ flex: "none" }}>
          {tail || count}
        </span>
      </span>
    </div>
  );
}

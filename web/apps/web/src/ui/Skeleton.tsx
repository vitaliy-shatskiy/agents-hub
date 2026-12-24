import { useEffect, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx } from "./ui";

// Fixed widths, so the bars do not jitter between renders.
const tableBars = [
  [56, 232, 44, 88, 96],
  [56, 176, 60, 72, 120],
  [56, 264, 44, 96, 72],
  [56, 208, 52, 80, 96],
];
const treeBars: [number, number][] = [
  [0, 120],
  [1, 152],
  [2, 104],
  [2, 136],
  [1, 88],
  [0, 144],
  [1, 112],
];

export interface SkeletonProps {
  variant?: "table" | "tree" | "text" | "block";
  rows?: number;
  width?: number | string;
  height?: number | string;
  label?: string;
  /** A wait under about 300 ms shows no skeleton. */
  delay?: number;
  className?: string;
}

export function Skeleton({ variant = "table", rows = 5, width, height, label, delay = 0, className }: SkeletonProps) {
  const [shown, setShown] = useState(delay <= 0);
  useEffect(() => {
    if (delay <= 0) return;
    const timer = setTimeout(() => setShown(true), delay);
    return () => clearTimeout(timer);
  }, [delay]);
  if (!shown) return null;
  const lines = Array.from({ length: rows }, (_, i) => i);
  return (
    <div className={cx("ah-skeleton", `ah-skeleton--${variant}`, className)} role="status" aria-busy="true" aria-label={label ?? t("uiList.skeleton.loading")}>
      {variant === "block" ? (
        <div className="ah-skeleton__bar ah-skeleton__block" style={{ width: width ?? "100%", height: height ?? 96 }} />
      ) : (
        lines.map((i) => {
          if (variant === "tree") {
            const [depth, bar] = treeBars[i % treeBars.length]!;
            return (
              <div key={i} className="ah-skeleton__row" style={{ paddingLeft: 36 + depth * 8 }}>
                <span className="ah-skeleton__box" />
                <span className="ah-skeleton__bar" style={{ width: bar }} />
              </div>
            );
          }
          if (variant === "text") {
            return (
              <div key={i} className="ah-skeleton__row" style={{ height: 20, padding: 0 }}>
                <span className="ah-skeleton__bar" style={{ width: i === rows - 1 ? "60%" : i % 2 ? "92%" : "100%" }} />
              </div>
            );
          }
          return (
            <div key={i} className="ah-skeleton__row">
              {tableBars[i % tableBars.length]!.map((w, j) => (
                <span key={j} className="ah-skeleton__bar" style={j === 1 ? { flex: "1 1 auto", maxWidth: w } : { width: w }} />
              ))}
            </div>
          );
        })
      )}
    </div>
  );
}

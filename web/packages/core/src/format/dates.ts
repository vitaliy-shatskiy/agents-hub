import { t } from "../i18n/t";

const p2 = (n: number) => String(n).padStart(2, "0");

/** DD.MM.YYYY in the browser's time zone. */
export function formatDate(d: Date): string {
  return `${p2(d.getDate())}.${p2(d.getMonth() + 1)}.${d.getFullYear()}`;
}

/** DD.MM.YYYY HH:mm[:ss], 24-hour, in the browser's time zone. */
export function formatDateTime(d: Date, seconds = false): string {
  const time = `${p2(d.getHours())}:${p2(d.getMinutes())}`;
  return `${formatDate(d)} ${seconds ? `${time}:${p2(d.getSeconds())}` : time}`;
}

/** HH:mm, 24-hour, in the browser's time zone. */
export function formatTime(d: Date): string {
  return `${p2(d.getHours())}:${p2(d.getMinutes())}`;
}

/** Time left in whole minutes, rounded up: "13 h 48 min", "59 min"; nothing ticks by the second. */
export function formatLeft(ms: number): string {
  const minutes = Math.max(0, Math.ceil(ms / 60_000));
  return minutes < 60 ? t("duration.m", { m: minutes }) : t("duration.hm", { h: Math.floor(minutes / 60), m: minutes % 60 });
}

/** A short countdown as mm:ss, rounded down, never below 00:00: "08:41". */
export function formatClock(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000));
  return `${p2(Math.floor(s / 60))}:${p2(s % 60)}`;
}

/** Activity feed only: "just now", "N min ago", "N h ago", then the date and time. */
export function formatRelative(d: Date, now: Date): string {
  const minutes = Math.floor((now.getTime() - d.getTime()) / 60_000);
  if (minutes < 1) return t("relative.now");
  if (minutes < 60) return t("relative.minutes", { n: minutes });
  if (minutes < 24 * 60) return t("relative.hours", { n: Math.floor(minutes / 60) });
  return formatDateTime(d);
}

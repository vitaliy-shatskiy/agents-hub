import type { ComponentProps } from "react";
import { Button, type ButtonProps } from "../ui/Button";
import { FieldSlot, Textarea } from "../ui/FieldSlot";
import { InboxCard, type InboxCardProps } from "../ui/InboxCard";
import { Priority, TaskStatus } from "../ui/TaskStatus";
import { useWriteLock } from "./readOnly";

// In a read-only session a write control stays in place, locked; a click gives the info toast and opens nothing.

export function WriteButton(p: ButtonProps) {
  const lock = useWriteLock();
  return <Button {...p} locked={lock.locked} onLockedClick={lock.tried} />;
}

export function WriteStatus(p: ComponentProps<typeof TaskStatus>) {
  const lock = useWriteLock();
  return <TaskStatus {...p} onChange={lock.locked ? undefined : p.onChange} />;
}

export function WritePriority(p: ComponentProps<typeof Priority>) {
  const lock = useWriteLock();
  return <Priority {...p} onChange={lock.locked ? undefined : p.onChange} />;
}

export function WriteFieldSlot(p: ComponentProps<typeof FieldSlot>) {
  const lock = useWriteLock();
  return <FieldSlot {...p} locked={lock.locked} onLockedClick={lock.tried} />;
}

export function WriteInboxCard(p: InboxCardProps) {
  const lock = useWriteLock();
  return <InboxCard {...p} answerLocked={lock.locked} onLockedClick={lock.tried} />;
}

export function WriteTextarea(p: ComponentProps<typeof Textarea>) {
  const lock = useWriteLock();
  return <Textarea {...p} disabled={lock.locked !== null || p.disabled} title={lock.locked ?? p.title} />;
}

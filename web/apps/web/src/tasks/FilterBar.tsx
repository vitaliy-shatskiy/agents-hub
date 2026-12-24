import { useEffect, useLayoutEffect, useRef, useState, type KeyboardEvent, type ReactNode, type RefObject } from "react";
import { Button as AriaButton, Dialog, MenuTrigger, Popover } from "react-aria-components";
import { formatDate } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import type { IconName } from "@agentshub/core/icons";
import { activeFields, barFields, changedByOf, clearField, fieldActive, presetOf, sinceOf, type BarField, type Grouping, type OrgScope, type SincePreset, type TaskFilter, type TasksUrl } from "@agentshub/core/tasks/filter";
import { statusOrder, type DisplayStatus, type Priority as PriorityLevel, type Size } from "@agentshub/core/tasks/vocab";
import { projectList } from "../shell/ProjectSwitcher";
import { useStore } from "../state";
import { Button } from "../ui/Button";
import { Chip } from "../ui/Chip";
import { MenuBody, type MenuSpec } from "../ui/ContextMenu";
import { Priority, TaskStatus } from "../ui/TaskStatus";
import { cx, Icon } from "../ui/ui";
import { pressedKey } from "../ui/shortcut";
import "./filterbar.css";

const priorities: readonly PriorityLevel[] = ["P0", "P1", "P2", "P3", "P4"];
const sizes: readonly Size[] = ["XS", "S", "M", "L"];
const authors = ["owner", "agent"] as const;
const presets: readonly SincePreset[] = ["today", "3d", "7d"];
const findOver = 8;

const fieldIcon: Record<BarField, IconName> = { status: "unrelated", priority: "flag", type: "task", labels: "tag", by: "user", size: "unfold-more", since: "time", text: "search" };
const fieldName = (f: BarField) => t(`tasksList.filter.${f}`);
const presetWord: Record<SincePreset, () => string> = { today: () => t("tasksList.filter.today"), "3d": () => t("tasksList.filter.days3"), "7d": () => t("tasksList.filter.days7") };

export interface FilterOptions {
  types: string[];
  labels: string[];
}

export interface FilterBarProps {
  url: TasksUrl;
  filter: TaskFilter;
  setUrl: (u: TasksUrl, replace?: boolean) => void;
  options: FilterOptions;
  scopeName: string;
  /** A function gets the fold step (1: New task without its kbd, 8: an icon). */
  children?: ReactNode | ((fold: number) => ReactNode);
  start?: ReactNode;
  /** Changes when the right end changes width on its own, so the fold is measured again. */
  foldKey?: string | number;
}

/** Folded one step at a time, only as far as needed: 1 New task kbd, 2 scope chips, 3 filter chips into "Filters:
 * N", 4 Group to an icon, 5 Search shrinks, 6 Search to an icon, 7 List / Board icons only, 8 New task icon. */
export const foldSteps = 8;

const editable = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(el.tagName) || el.closest("[role='dialog'],[role='menu']") !== null);

function SearchTasks({ value, onApply, icon, narrow, slash }: { value: string; onApply: (text: string) => void; icon: boolean; narrow: boolean; slash: RefObject<(() => void) | null> }) {
  const [text, setText] = useState(value);
  const [open, setOpen] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const timer = useRef<number | undefined>(undefined);
  // The echo of the value this field applied keeps the text being typed; any other new value (a saved view, Back)
  // replaces it.
  const applied = useRef(value);
  useEffect(() => {
    if (value === applied.current) return;
    applied.current = value;
    setText(value);
  }, [value]);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  slash.current = () => (icon ? setOpen(true) : input.current?.focus());
  const apply = (v: string) => {
    window.clearTimeout(timer.current);
    const next = v.trim();
    if (next === value) return;
    applied.current = next;
    onApply(next);
  };
  const field = (
    <div className="ah-input ah-tsearch__input">
      <Icon name="search" />
      <input
        name="task-search"
        ref={input}
        className="ah-input__el"
        type="search"
        autoFocus={icon}
        aria-label={t("tasksList.search")}
        placeholder={t("tasksList.search")}
        aria-keyshortcuts="/"
        value={text}
        onChange={(e) => {
          const v = e.target.value;
          setText(v);
          window.clearTimeout(timer.current);
          timer.current = window.setTimeout(() => apply(v), 300);
        }}
        onKeyDown={(e) => {
          if (e.key === "Enter") {
            e.preventDefault();
            apply(text);
          } else if (e.key === "Escape") {
            e.preventDefault();
            e.stopPropagation();
            if (text !== "") {
              setText("");
              apply("");
            } else if (icon) setOpen(false);
            else e.currentTarget.blur();
          }
        }}
        onBlur={() => apply(text)}
      />
      {!icon && text === "" && <kbd className="ah-kbd">/</kbd>}
    </div>
  );
  if (!icon)
    return (
      <div className={cx("ah-field ah-tbar__shrink ah-tsearch", narrow && "ah-tsearch--narrow")} data-tsearch="">
        {field}
      </div>
    );
  const tip = t("uiList.seg.withKey", { label: t("tasksList.search"), key: "/" });
  return (
    <>
      <button ref={trigger} type="button" className={cx("ah-btn ah-btn--ghost ah-btn--icon ah-btn--sm", value !== "" && "ah-btn--pressed")} aria-label={tip} title={tip} data-tsearch="" onClick={() => setOpen(true)}>
        <Icon name="search" />
      </button>
      <Popover className="ah-overlay" triggerRef={trigger} isOpen={open} onOpenChange={setOpen} placement="bottom start" offset={4}>
        <Dialog className="ah-popover ah-tsearch__pop" aria-label={t("tasksList.search")}>
          {field}
        </Dialog>
      </Popover>
    </>
  );
}

const unique = (xs: string[]) => [...new Set(xs)].sort((a, b) => a.localeCompare(b));
type Value = { id: string; word: string };

function valuesOf(field: BarField, filter: TaskFilter, options: FilterOptions): Value[] {
  switch (field) {
    case "status":
      return statusOrder.map((s) => ({ id: s, word: t(`uiList.status.${s}`) }));
    case "priority":
      return priorities.map((p) => ({ id: p, word: p }));
    case "type":
      return unique([...options.types, ...filter.types]).map((x) => ({ id: x, word: x }));
    case "labels":
      return unique([...options.labels, ...filter.labels]).map((x) => ({ id: x, word: x }));
    case "by":
      return authors.map((a) => ({ id: a, word: t(`tasksList.filter.${a}`) }));
    case "size":
      return sizes.map((s) => ({ id: s, word: s }));
    default:
      return [];
  }
}

const isSet = (f: BarField) => f !== "since" && f !== "text";

function picked(field: BarField, f: TaskFilter): string[] {
  switch (field) {
    case "status":
      return f.statuses ?? [...statusOrder];
    case "priority":
      return [...f.priorities];
    case "type":
      return [...f.types];
    case "labels":
      return [...f.labels];
    case "by":
      return f.changedBy ? [f.changedBy] : [];
    case "size":
      return [...f.sizes];
    default:
      return [];
  }
}

function summarize(words: string[], total: number): string {
  if (words.length === 1) return words[0]!;
  if (words.length === 2) return t("tasksList.filter.list", { first: words[0]!, second: words[1]! });
  return t("tasksList.filter.nOf", { n: words.length, total });
}

const sinceWord = (since: string, now: Date) => {
  const p = presetOf(since, now);
  return p ? presetWord[p]() : t("tasksList.filter.sinceDate", { date: formatDate(new Date(since.length === 10 ? `${since}T00:00` : since)) });
};

function valueText(field: BarField, f: TaskFilter, options: FilterOptions, now: Date): string | null {
  if (field === "since") return f.changedSince ? sinceWord(f.changedSince, now) : null;
  if (field === "text") return f.text ? t("tasksList.filter.quoted", { text: f.text }) : null;
  if (field === "status" && f.statuses === null) return null;
  const all = valuesOf(field, f, options);
  const ids = picked(field, f);
  if (ids.length === 0) return null;
  return summarize(
    all.filter((v) => ids.includes(v.id)).map((v) => v.word),
    all.length,
  );
}

function patchOf(field: BarField, draft: string[] | string, f: TaskFilter, now: Date): Partial<TaskFilter> {
  const list = Array.isArray(draft) ? draft : [];
  const inOrder = <T extends string>(all: readonly T[]) => all.filter((x) => list.includes(x));
  switch (field) {
    case "status": {
      const s = inOrder(statusOrder);
      return { statuses: s.length === 0 || s.length === statusOrder.length ? null : s };
    }
    case "priority":
      return { priorities: inOrder(priorities) };
    case "size":
      return { sizes: inOrder(sizes) };
    case "type":
      return { types: [...list] };
    case "labels":
      return { labels: [...list] };
    case "by":
      return { changedBy: changedByOf(list) };
    case "since":
      return { changedSince: draft === "keep" ? f.changedSince : presets.includes(draft as SincePreset) ? sinceOf(draft as SincePreset, now) : null };
    case "text":
      return { text: typeof draft === "string" ? draft.trim() : "" };
  }
}

function draftOf(field: BarField, f: TaskFilter, now: Date): string[] | string {
  if (field === "since") return f.changedSince === null ? "" : (presetOf(f.changedSince, now) ?? "keep");
  if (field === "text") return f.text;
  return picked(field, f);
}

type Step = { step: "fields" } | { step: "field"; field: BarField };

/** Nothing applies before Apply or Enter. An applied change drops the saved view the rows came from. */
export function FilterBar({ url, filter, setUrl, options, scopeName, children, start, foldKey }: FilterBarProps) {
  const now = new Date();
  const change = (patch: Partial<TaskFilter>) => setUrl({ ...url, saved: null, filter: { ...filter, ...patch } });

  const [panel, setPanel] = useState<Step | null>(null);
  const [draft, setDraft] = useState<string[] | string>([]);
  const [find, setFind] = useState("");
  const [findValue, setFindValue] = useState("");
  const [cursor, setCursor] = useState(0);
  const anchor = useRef<HTMLElement | null>(null);
  const opener = useRef<{ el: HTMLElement | null; field: BarField | null }>({ el: null, field: null });
  const bar = useRef<HTMLDivElement>(null);
  const addRef = useRef<HTMLButtonElement>(null);
  const wasOpen = useRef(false);

  // Focus returns to the opener; if it is gone, to the field's chip, else "Filter".
  useEffect(() => {
    if (panel !== null) {
      wasOpen.current = true;
      return;
    }
    if (!wasOpen.current) return;
    wasOpen.current = false;
    const back = () => {
      const { el, field } = opener.current;
      const target = el?.isConnected ? el : ((field && bar.current?.querySelector<HTMLElement>(`[data-field="${field}"]`)) ?? addRef.current);
      target?.focus();
    };
    const id = requestAnimationFrame(back);
    return () => cancelAnimationFrame(id);
  }, [panel]);

  const active = activeFields(filter).filter((f) => f !== "text");
  const chipFields = barFields.filter((f) => f !== "text");

  // Each render measures the line and folds one more step while it overflows; a new width or content starts from
  // nothing folded, before paint.
  const [fold, setFold] = useState(0);
  useLayoutEffect(() => {
    const el = bar.current;
    if (el && fold < foldSteps && el.scrollWidth > el.clientWidth + 1) setFold(fold + 1);
  });
  // A shorter chip value may unfold a step.
  const contentKey = JSON.stringify([active.map((f) => [f, valueText(f, filter, options, now)]), url.group, filter.projects, filter.org, scopeName, foldKey ?? null]);
  const lastKey = useRef(contentKey);
  useLayoutEffect(() => {
    if (lastKey.current === contentKey) return;
    lastKey.current = contentKey;
    setFold(0);
  }, [contentKey]);
  useEffect(() => {
    const el = bar.current;
    if (!el || typeof ResizeObserver === "undefined") return;
    let width = el.clientWidth;
    const ro = new ResizeObserver(() => {
      if (el.clientWidth === width) return;
      width = el.clientWidth;
      setFold(0);
    });
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const slash = useRef<(() => void) | null>(null);
  useEffect(() => {
    const onKey = (e: globalThis.KeyboardEvent) => {
      if (pressedKey(e, ["/"]) === null || e.ctrlKey || e.altKey || e.metaKey || e.defaultPrevented || editable(e.target)) return;
      // A hidden pane (kept mounted) takes no key.
      if (!bar.current || bar.current.closest('[aria-hidden="true"]') !== null) return;
      e.preventDefault();
      slash.current?.();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);
  const openField = (field: BarField) => {
    setDraft(draftOf(field, filter, now));
    setFindValue("");
    setPanel({ step: "field", field });
  };
  const openFrom = (el: HTMLElement, field: BarField | null) => {
    anchor.current = el;
    opener.current = { el, field };
    setFind("");
    setCursor(0);
    if (field) openField(field);
    else setPanel({ step: "fields" });
  };
  const close = () => setPanel(null);
  const apply = (field: BarField) => {
    opener.current.field = field;
    change(patchOf(field, draft, filter, now));
    close();
  };
  const remove = (field: BarField) => change(clearField(field));
  const back = () => {
    setFind("");
    setCursor(0);
    setPanel({ step: "fields" });
  };

  const shownFields = chipFields.filter((f) => fieldName(f).toLowerCase().includes(find.trim().toLowerCase()));
  const onFindKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      const n = shownFields.length;
      if (n > 0) setCursor((c) => (e.key === "ArrowDown" ? (c + 1) % n : (c - 1 + n) % n));
    } else if (e.key === "Enter") {
      e.preventDefault();
      const f = shownFields[Math.min(cursor, shownFields.length - 1)];
      if (f) openField(f);
    }
  };
  const onPanelKey = (e: KeyboardEvent<HTMLElement>) => {
    if (panel?.step !== "field") return;
    if (e.key === "Escape") {
      // Escape on a field steps back to the fields; on the fields the popover's own Escape closes.
      e.preventDefault();
      e.stopPropagation();
      back();
    } else if (e.key === "Enter" && !(e.target instanceof HTMLButtonElement)) {
      e.preventDefault();
      apply(panel.field);
    }
  };

  const projects = useStore(projectList)?.items ?? [];
  const projectNames = (filter.projects ?? []).map((k) => projects.find((p) => p.key === k)?.name ?? k);
  const projectWord = projectNames.length === 0 ? t("tasksFrame.allProjects") : projectNames.length === 1 ? scopeName : projectNames.join(", ");
  const orgNames: Record<OrgScope, string> = { all: t("tasksList.filter.orgAll"), personal: t("tasksList.filter.orgPersonal"), work: t("tasksList.filter.orgWork") };

  const [groupOpen, setGroupOpen] = useState(false);
  const groupItems: MenuSpec[] = (["none", "status", "project", "type"] as Grouping[]).map((g) => ({ id: g, label: t(`tasksList.group.${g}`), checked: url.group === g }));
  const groupWord = url.group === "none" ? t("tasksList.group.noValue") : t(`tasksList.group.${url.group}`);

  const step = (s: Step) => {
    if (s.step === "fields")
      return (
        <>
          <div className="ah-field ah-fbar__find">
            <div className="ah-input">
              <Icon name="search" />
              <input
                name="filter-find"
                className="ah-input__el"
                autoFocus
                aria-label={t("tasksList.filter.find")}
                placeholder={t("tasksList.filter.find")}
                value={find}
                onChange={(e) => {
                  setFind(e.target.value);
                  setCursor(0);
                }}
                onKeyDown={onFindKey}
              />
            </div>
          </div>
          <div className="ah-fbar__list">
            {shownFields.map((f, i) => (
              <button key={f} type="button" className={cx("ah-menu__item", "ah-fbar__row", i === cursor && "ah-menu__item--active")} data-field={f} onClick={() => openField(f)}>
                <span className="ah-menu__icon">
                  <Icon name={fieldIcon[f]} />
                </span>
                <span className="ah-menu__label">{fieldName(f)}</span>
                <span className="ah-fbar__row-val">{valueText(f, filter, options, now) ?? t("tasksList.filter.any")}</span>
                <Icon name="chevron-right" size={12} />
              </button>
            ))}
          </div>
        </>
      );
    const field = s.field;
    const name = fieldName(field);
    const all = valuesOf(field, filter, options);
    const list = Array.isArray(draft) ? draft : [];
    const count = isSet(field) ? (list.length === 0 || (field === "status" && list.length === all.length) ? t("tasksList.filter.any") : t("tasksList.filter.nOf", { n: list.length, total: all.length })) : null;
    const shownValues = all.length > findOver && findValue.trim() ? all.filter((v) => v.word.toLowerCase().includes(findValue.trim().toLowerCase())) : all;
    const face = (v: Value) => (field === "status" ? <TaskStatus status={v.id as DisplayStatus} /> : field === "priority" ? <Priority value={v.id as PriorityLevel} /> : <span>{v.word}</span>);
    return (
      <>
        <div className="ah-fbar__head">
          <button type="button" className="ah-btn ah-btn--ghost ah-btn--icon ah-btn--sm" aria-label={t("tasksList.filter.back")} title={t("tasksList.filter.back")} onClick={back}>
            <Icon name="arrow-left" />
          </button>
          <span className="ah-fbar__name">{name}</span>
          {count !== null && <span className="ah-fbar__count">{count}</span>}
        </div>
        {isSet(field) && all.length > findOver && (
          <div className="ah-field ah-fbar__find">
            <div className="ah-input">
              <Icon name="search" />
              <input name="filter-find-value" className="ah-input__el" aria-label={t("tasksList.filter.findValue")} placeholder={t("tasksList.filter.findValue")} value={findValue} onChange={(e) => setFindValue(e.target.value)} />
            </div>
          </div>
        )}
        {isSet(field) && (
          <div className="ah-fbar__list" role="group" aria-label={name}>
            {shownValues.map((v, i) => (
              <label key={v.id} className="ah-check ah-fbar__value">
                <input
                  name="filter-value"
                  type="checkbox"
                  className="ah-check__el"
                  autoFocus={i === 0 && all.length <= findOver}
                  aria-label={v.word}
                  checked={list.includes(v.id)}
                  onChange={(e) => {
                    const on = e.currentTarget.checked;
                    setDraft(all.map((x) => x.id).filter((id) => (id === v.id ? on : list.includes(id))));
                  }}
                />
                <span className="ah-check__box" aria-hidden="true">
                  <Icon name="checkmark" size={12} />
                </span>
                <span className="ah-check__text">{face(v)}</span>
              </label>
            ))}
          </div>
        )}
        {field === "since" && (
          <div className="ah-fbar__list" role="radiogroup" aria-label={name}>
            {[...presets.map((p) => ({ id: p, word: presetWord[p]() })), ...(draftOf("since", filter, now) === "keep" ? [{ id: "keep", word: sinceWord(filter.changedSince!, now) }] : [])].map((v, i) => (
              <label key={v.id} className="ah-check ah-check--radio ah-fbar__value">
                <input type="radio" className="ah-check__el" name="ah-fbar-since" autoFocus={i === 0} checked={draft === v.id} onChange={() => setDraft(v.id)} />
                <span className="ah-check__box" aria-hidden="true">
                  <span className="ah-check__dot" />
                </span>
                <span className="ah-check__text">{v.word}</span>
              </label>
            ))}
          </div>
        )}
        {field === "text" && (
          <div className="ah-fbar__list">
            <div className="ah-input">
              <Icon name="search" />
              <input name="filter-text" className="ah-input__el" autoFocus aria-label={name} placeholder={t("tasksList.filter.textHint")} value={typeof draft === "string" ? draft : ""} onChange={(e) => setDraft(e.target.value)} />
            </div>
          </div>
        )}
        <div className="ah-fbar__foot">
          <Button variant="primary" small kbd={t("tasksList.filter.applyKey")} onClick={() => apply(field)}>
            {t("tasksList.filter.apply")}
          </Button>
          {fieldActive(filter, field) && (
            <Button
              variant="ghost"
              small
              onClick={() => {
                remove(field);
                close();
              }}
            >
              {t("tasksList.filter.clear")}
            </Button>
          )}
        </div>
      </>
    );
  };

  return (
    <div ref={bar} role="toolbar" aria-label={t("tasksList.filter.label")} className="ah-tbar ah-fbar-row" data-fold={fold}>
      {start}
      <SearchTasks value={filter.text} onApply={(text) => setUrl({ ...url, saved: null, filter: { ...filter, text } }, true)} icon={fold >= 6} narrow={fold >= 5} slash={slash} />
      <Icon name="filter" />
      {fold < 2 && <Chip icon={false}>{t("tasksList.filter.withValue", { name: t("tasksList.filter.project"), value: projectWord })}</Chip>}
      {fold < 2 && <Chip icon={false}>{t("tasksList.filter.withValue", { name: t("tasksList.filter.org"), value: orgNames[filter.org] })}</Chip>}
      <span className={cx("ah-fbar", fold >= 3 && "ah-fbar--collapsed")} role="group" aria-label={t("tasksList.filter.fields")}>
        {fold >= 3 && active.length > 0 && (
          <button
            ref={addRef}
            type="button"
            className="ah-chip ah-chip--btn ah-fbar__folded"
            title={active.map((f) => t("tasksList.filter.withValue", { name: fieldName(f), value: valueText(f, filter, options, now) ?? t("tasksList.filter.any") })).join("\n")}
            onClick={(e) => openFrom(e.currentTarget, null)}
          >
            <Icon name="filter" size={12} />
            <span>{t("tasksList.filter.folded", { n: active.length })}</span>
          </button>
        )}
        {(fold < 3 ? active : []).map((f) => {
          const name = fieldName(f);
          return (
            <span key={f} className="ah-fchip">
              <button
                type="button"
                className="ah-chip ah-chip--btn ah-fchip__main"
                data-field={f}
                onClick={(e) => openFrom(e.currentTarget, f)}
                onKeyDown={(e) => {
                  if (e.key !== "Delete" && e.key !== "Backspace") return;
                  e.preventDefault();
                  opener.current = { el: null, field: null };
                  remove(f);
                  requestAnimationFrame(() => addRef.current?.focus());
                }}
              >
                <span>
                  {t("tasksList.filter.prefix", { name })}
                  <span className="ah-fchip__value">{valueText(f, filter, options, now) ?? t("tasksList.filter.any")}</span>
                </span>
              </button>
              <button type="button" className="ah-chip ah-chip--btn ah-fchip__x" aria-label={t("tasksList.filter.remove", { name })} title={t("tasksList.filter.remove", { name })} onClick={() => remove(f)}>
                <Icon name="close" size={12} />
              </button>
            </span>
          );
        })}
        {(fold < 3 || active.length === 0) && active.length < chipFields.length && (
          <button ref={addRef} type="button" className="ah-btn ah-btn--ghost ah-btn--sm ah-fbar__add" onClick={(e) => openFrom(e.currentTarget, null)}>
            <Icon name="add" />
            <span className="ah-btn__label">{t("tasksList.filter.add")}</span>
          </button>
        )}
      </span>
      <Popover className="ah-overlay" triggerRef={anchor} isOpen={panel !== null} onOpenChange={(o) => !o && close()} placement="bottom start" offset={4}>
        <Dialog className="ah-menu ah-fbar__panel" aria-label={panel?.step === "field" ? fieldName(panel.field) : t("tasksList.filter.label")}>
          <div className="contents" onKeyDown={onPanelKey}>
            {panel && step(panel)}
          </div>
        </Dialog>
      </Popover>
      <MenuTrigger isOpen={groupOpen} onOpenChange={setGroupOpen}>
        {fold >= 4 ? (
          <AriaButton className="ah-btn ah-btn--ghost ah-btn--icon ah-btn--sm" aria-label={t("tasksList.filter.withValue", { name: t("tasksList.group.label"), value: groupWord })}>
            <Icon name="group" />
          </AriaButton>
        ) : (
          <AriaButton className="ah-chip ah-chip--btn">
            <span>{t("tasksList.filter.withValue", { name: t("tasksList.group.label"), value: groupWord })}</span>
            <Icon name="chevron-down" size={12} />
          </AriaButton>
        )}
        <Popover className="ah-overlay" placement="bottom start" offset={4}>
          <MenuBody
            items={groupItems}
            label={t("tasksList.group.label")}
            mode="radio"
            oneClick
            onPick={(e) => {
              setGroupOpen(false);
              setUrl({ ...url, group: e.id as Grouping });
            }}
          />
        </Popover>
      </MenuTrigger>
      {children && <div className="ah-fbar__end">{typeof children === "function" ? children(fold) : children}</div>}
    </div>
  );
}

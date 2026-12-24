import { useEffect, useRef, useState } from "react";
import { Button as AriaButton, MenuTrigger, Popover } from "react-aria-components";
import type { FactsFilter, FactsUrl } from "@agentshub/core/facts/filter";
import { factTypes } from "@agentshub/core/facts/vocab";
import { t } from "@agentshub/core/i18n/t";
import { Chip } from "../ui/Chip";
import { MenuBody, type MenuEntry } from "../ui/ContextMenu";
import { SegmentedControl } from "../ui/SegmentedControl";
import { Icon } from "../ui/ui";
import { openCard } from "./tabs";

export const textDelayMs = 300;

/** What each chip would leave, with the other filters as they are. */
export interface FactChipCounts {
  stale: number;
  needsCheck: number;
  conflicts: number;
  fileOwned: number;
  personalShown: number;
  retired: number;
}

export interface FactFilterBarProps {
  url: FactsUrl;
  filter: FactsFilter;
  setUrl: (u: FactsUrl, replace?: boolean) => void;
  /** Null until the first answer. */
  counts: FactChipCounts | null;
  workMode?: boolean;
  scopeName: string;
  /** In a memory card's tab the Facts | File switch sits above, so the bar shows none. */
  inCard?: boolean;
}

const toggle = <T extends string>(list: readonly T[], v: T): T[] => (list.includes(v) ? list.filter((x) => x !== v) : [...list, v]);

function TypeChip({ types, onPick }: { types: string[]; onPick: (e: MenuEntry) => void }) {
  const [open, setOpen] = useState(false);
  const summary = types.length === 0 ? t("facts.list.filter.typeAny") : types.length === 1 ? types[0]! : t("facts.list.filter.typeMore", { first: types[0]!, n: types.length - 1 });
  const name = t("facts.list.filter.type");
  return (
    <MenuTrigger isOpen={open} onOpenChange={setOpen}>
      <AriaButton className="ah-btn ah-btn--ghost ah-btn--sm">
        <span className="ah-btn__label">{t("facts.list.filter.typeWith", { value: summary })}</span>
        <Icon name="chevron-down" size={12} />
      </AriaButton>
      <Popover className="ah-overlay" placement="bottom start" offset={4}>
        <MenuBody items={factTypes.map((v) => ({ id: v, label: v, checked: types.includes(v) }))} label={name} mode="check" onPick={onPick} />
      </Popover>
    </MenuTrigger>
  );
}

export function FactFilterBar({ url, filter, setUrl, counts, workMode = false, scopeName, inCard = false }: FactFilterBarProps) {
  // Writes start from the URL's filter, never the effective one: Org = Work must not write `personal=0` into the
  // address.
  const change = (patch: Partial<FactsFilter>, replace = false) => setUrl({ ...url, filter: { ...url.filter, ...patch } }, replace);

  const [text, setText] = useState(filter.text);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const latest = useRef({ change });
  latest.current = { change };
  useEffect(() => setText(filter.text), [filter.text]);
  useEffect(() => () => clearTimeout(timer.current), []);
  const onText = (v: string) => {
    setText(v);
    clearTimeout(timer.current);
    timer.current = setTimeout(() => latest.current.change({ text: v }, true), textDelayMs);
  };

  const word = (key: "stale" | "needsCheck" | "conflicts" | "fileOwned", n: number | undefined) => (n === undefined ? t(`facts.list.filter.${key}Bare`) : t(`facts.list.filter.${key}`, { n }));
  const personalLabel = !filter.personal ? t("facts.list.filter.personalHidden") : counts ? t("facts.list.filter.personalShown", { n: counts.personalShown }) : t("facts.list.filter.personalShownBare");
  const retiredLabel = !filter.retired ? t("facts.list.filter.retiredHidden") : counts ? t("facts.list.filter.retiredShown", { n: counts.retired }) : t("facts.list.filter.retiredShownBare");
  const card = filter.card;

  return (
    <div role="toolbar" aria-label={t("facts.list.filter.label")} className="ah-facts__toolbar">
      {!inCard && (
        <SegmentedControl<"facts" | "file">
          label={t("facts.list.view.label")}
          items={[
            { id: "facts", label: t("facts.list.view.facts"), icon: "table" },
            { id: "file", label: t("facts.list.view.file"), icon: "article", disabled: card ? null : t("facts.list.view.fileNone"), title: card ? t("facts.list.view.fileTitle") : undefined },
          ]}
          value="facts"
          onChange={(v) => v === "file" && card && openCard(card, "file")}
        />
      )}
      <span className="ah-facts__funnel">
        <Icon name="filter" label={t("facts.list.filter.glyph")} />
      </span>
      <Chip icon={false}>{t("facts.list.filter.scope", { name: scopeName })}</Chip>
      <Chip icon="time" tone={filter.stale ? "warning" : undefined} pressed={filter.stale} onClick={() => change({ stale: !filter.stale })} title={t("facts.list.filter.staleTitle")}>
        {word("stale", counts?.stale)}
      </Chip>
      <Chip icon="time" tone={filter.needsCheck ? "info" : undefined} pressed={filter.needsCheck} onClick={() => change({ needsCheck: !filter.needsCheck })} title={t("facts.list.filter.needsCheckTitle")}>
        {word("needsCheck", counts?.needsCheck)}
      </Chip>
      {((counts?.fileOwned ?? 1) > 0 || filter.fileOwned) && (
        <Chip icon="lock" pressed={filter.fileOwned} onClick={() => change({ fileOwned: !filter.fileOwned })} title={t("facts.list.filter.fileOwnedTitle")}>
          {word("fileOwned", counts?.fileOwned)}
        </Chip>
      )}
      {((counts?.conflicts ?? 0) > 0 || filter.conflicts) && (
        <Chip icon="compare" tone="warning" pressed={filter.conflicts} onClick={() => change({ conflicts: !filter.conflicts })} title={t("facts.list.filter.conflictsTitle")}>
          {word("conflicts", counts?.conflicts ?? 0)}
        </Chip>
      )}
      <Chip icon={filter.retired ? "eye" : "eye-crossed"} pressed={filter.retired} onClick={() => change({ retired: !filter.retired })} title={t("facts.list.filter.retiredTitle")}>
        {retiredLabel}
      </Chip>
      {!workMode && (
        <Chip icon="user" pressed={filter.personal} onClick={() => change({ personal: !filter.personal })}>
          {personalLabel}
        </Chip>
      )}
      <TypeChip types={filter.types} onPick={(e) => change({ types: toggle(filter.types, e.id) })} />
      <div className="ah-input ah-facts__search">
        <Icon name="search" />
        <input name="fact-text" className="ah-input__el" type="search" aria-label={t("facts.list.filter.text")} placeholder={t("facts.list.filter.text")} value={text} onChange={(e) => onText(e.target.value)} />
      </div>
    </div>
  );
}

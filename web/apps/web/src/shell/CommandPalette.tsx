import { Autocomplete, Dialog, Header, Input, Menu, MenuItem, MenuSection, Modal, ModalOverlay, TextField, useFilter } from "react-aria-components";
import { t } from "@agentshub/core/i18n/t";
import { ShortcutHints } from "../ui/ShortcutHints";
import { cx, Icon, useRowPick } from "../ui/ui";
import type { IconName } from "@agentshub/core/icons";

export interface PaletteItem {
  id: string;
  label: string;
  icon: IconName;
  hint?: string;
  kbd?: string;
  /** Found by the hub for the typed text, so never filtered again by its label. */
  found?: boolean;
  run: () => void;
}

export interface PaletteGroup {
  title: string;
  items: PaletteItem[];
}

/** The caller owns the query, so typed text survives a close and an expired session (D120). */
export function CommandPalette({ open, onOpenChange, query, onQuery, groups }: { open: boolean; onOpenChange: (open: boolean) => void; query: string; onQuery: (q: string) => void; groups: PaletteGroup[] }) {
  const { contains } = useFilter({ sensitivity: "base" });
  const items = new Map(groups.flatMap((g) => g.items.map((i) => [i.id, i] as const)));
  // Matched by the hub (description, id), so the label filter would wrongly hide it.
  const filter = (text: string, input: string, node: { key: unknown }) => items.get(String(node.key))?.found === true || contains(text, input);
  const run = (key: string) => {
    const item = items.get(key);
    if (!item) return;
    onQuery("");
    onOpenChange(false);
    item.run();
  };
  const rows = useRowPick(run, ["Enter"], query.trim() !== "");
  return (
    <ModalOverlay isOpen={open} onOpenChange={onOpenChange} isDismissable className="ah-layer ah-palette-layer">
      <div className="ah-scrim" />
      <Modal className="ah-palette">
        <Dialog className="contents" aria-label={t("palette.label")}>
          <div className="contents" {...rows.wrap}>
            <Autocomplete inputValue={query} onInputChange={onQuery} filter={filter}>
              <TextField className="ah-palette__input" aria-label={t("palette.label")} autoFocus>
                <Icon name="search" />
                <Input className="ah-palette__el" role="combobox" aria-expanded placeholder={t("palette.placeholder")} />
              </TextField>
              <Menu className="ah-palette__list" aria-label={t("palette.label")} renderEmptyState={() => <div className="ah-empty">{t("palette.empty")}</div>} onAction={(key) => run(String(key))}>
                {groups
                  .filter((g) => g.items.length > 0)
                  .map((g) => (
                    <MenuSection key={g.title} id={g.title}>
                      <Header className="ah-palette__group">{g.title}</Header>
                      {g.items.map((i) => (
                        <MenuItem key={i.id} id={i.id} textValue={i.label} className={({ isFocusVisible }) => cx("ah-palette__item", rows.isActive(i.id, isFocusVisible) && "ah-palette__item--active")}>
                          <Icon name={i.icon} />
                          <span className="ah-palette__label">{i.label}</span>
                          {(i.hint || i.kbd) && (
                            <span className="ah-palette__end">
                              {i.hint && <span className="ah-palette__hint">{i.hint}</span>}
                              {i.kbd && <kbd className="ah-kbd">{i.kbd}</kbd>}
                            </span>
                          )}
                        </MenuItem>
                      ))}
                    </MenuSection>
                  ))}
              </Menu>
            </Autocomplete>
          </div>
          <div className="ah-palette__footer">
            <ShortcutHints
              items={[
                { keys: `${t("key.up")} ${t("key.down")}`, label: t("palette.move") },
                { keys: t("key.enter"), label: t("palette.run") },
                { keys: t("key.esc"), label: t("palette.close") },
              ]}
            />
          </div>
        </Dialog>
      </Modal>
    </ModalOverlay>
  );
}

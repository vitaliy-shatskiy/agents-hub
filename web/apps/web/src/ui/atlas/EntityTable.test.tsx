// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import icons from "virtual:ah-icons";
import { describe, expect, it, vi } from "vitest";
import { EntityTable } from "./EntityTable";

type Props = Parameters<typeof EntityTable>[0];

const base = (): Props => ({
  id: "facts",
  name: "facts",
  columns: [
    { name: "id", type: "uuid", key: "pk" },
    { name: "project_id", type: "uuid", key: "fk" },
    { name: "body", type: "text" },
  ],
  more: 0,
  box: { x: 40, y: 80, w: 224, h: 100 },
  selected: false,
  dimmed: false,
  tooltip: "facts: the verified claims",
  onClick: vi.fn(),
});

const drawn = (markup: string) => [...markup.matchAll(/ d="([^"]+)"/g)].map((m) => m[1]);
const iconPaths = (name: string) => {
  const set = icons[name]!;
  return drawn((set[12] ?? set[16])![1]);
};
const rows = (c: HTMLElement) => [...c.querySelectorAll(":scope > .ah-entity__row")] as HTMLElement[];
const css = () => readFileSync(resolve(import.meta.dirname, "../../design/bundle.css"), "utf8");
const tokens = () => readFileSync(resolve(import.meta.dirname, "../../design/tokens.css"), "utf8");

describe("EntityTable", () => {
  it("is placed by its box, carries data-entity and is a table with a header and a row per column", () => {
    const { container } = render(<EntityTable {...base()} />);
    const table = container.querySelector(".ah-entity") as HTMLElement;
    expect(table.getAttribute("data-entity")).toBe("facts");
    expect(table.getAttribute("role")).toBe("table");
    expect(table.className).toContain("ah-entity--abs");
    expect([table.style.left, table.style.top, table.style.width]).toEqual(["40px", "80px", "224px"]);
    expect(table.getAttribute("title")).toBe("facts: the verified claims");
    expect(screen.getByRole("table", { name: "Table facts" })).toBe(table);
    expect(table.querySelector(":scope > .ah-entity__head > svg + .ah-entity__name")!.textContent).toBe("facts");
    expect(rows(table).map((r) => [...r.children].map((c) => c.textContent))).toEqual([
      ["", "id", "uuid"],
      ["", "project_id", "uuid"],
      ["", "body", "text"],
    ]);
  });

  it("the height follows from the rows: the CSS gives the header 28 and a row 24, and the component sets no height", () => {
    expect(tokens()).toMatch(/--size-row-table:\s*28px/);
    expect(tokens()).toMatch(/--size-row:\s*24px/);
    expect(css()).toMatch(/\.ah-entity__head \{[^}]*height: var\(--size-row-table\)/);
    expect(css()).toMatch(/\.ah-entity__row \{[^}]*height: var\(--size-row\)/);
    // No explicit height: it follows from the rows.
    expect((render(<EntityTable {...base()} />).container.querySelector(".ah-entity") as HTMLElement).style.height).toBe("");
  });

  it("a primary key draws the permission icon with the accessible name Primary key, and the column in medium weight", () => {
    const { container } = render(<EntityTable {...base()} />);
    const [pk] = rows(container.querySelector(".ah-entity") as HTMLElement);
    const key = pk!.querySelector(".ah-entity__key.ah-entity__key--pk svg.ah-icon") as SVGElement;
    expect(key.getAttribute("aria-label")).toBe("Primary key");
    expect(key.getAttribute("role")).toBe("img");
    expect(key.getAttribute("width")).toBe("12");
    expect(drawn(key.innerHTML)).toEqual(iconPaths("permission"));
    expect(pk!.querySelector(".ah-entity__col")!.className).toContain("ah-entity__col--pk");
    expect(screen.getByRole("img", { name: "Primary key" })).toBe(key);
  });

  it("a foreign key draws the link icon, named Foreign key, not in the primary key style", () => {
    const { container } = render(<EntityTable {...base()} />);
    const fk = rows(container.querySelector(".ah-entity") as HTMLElement)[1]!;
    const slot = fk.querySelector(".ah-entity__key")!;
    expect(slot.className).not.toContain("ah-entity__key--pk");
    const key = slot.querySelector("svg.ah-icon") as SVGElement;
    expect(key.getAttribute("aria-label")).toBe("Foreign key");
    expect(drawn(key.innerHTML)).toEqual(iconPaths("link"));
    expect(fk.querySelector(".ah-entity__col")!.className).not.toContain("ah-entity__col--pk");
    expect(rows(container.querySelector(".ah-entity") as HTMLElement)[2]!.querySelector(".ah-entity__key")!.children).toHaveLength(0);
  });

  it("diff tints the row with its class and puts + - ~ in the key slot", () => {
    const columns: Props["columns"] = [
      { name: "added_col", type: "text", diff: "added" },
      { name: "gone_col", type: "text", diff: "removed" },
      { name: "kept_col", type: "text", diff: "changed" },
      { name: "plain", type: "text" },
    ];
    const { container } = render(<EntityTable {...base()} columns={columns} />);
    const r = rows(container.querySelector(".ah-entity") as HTMLElement);
    expect(r.map((x) => [...x.classList].filter((c) => c.startsWith("ah-entity__row--")))).toEqual([["ah-entity__row--added"], ["ah-entity__row--removed"], ["ah-entity__row--changed"], []]);
    expect(r.map((x) => x.querySelector(".ah-entity__key")!.textContent)).toEqual(["+", "-", "~", ""]);
    expect(r[0]!.querySelector(".ah-entity__key [class^='ah-diff__']")!.className).toBe("ah-diff__added");
    expect(screen.getByRole("img", { name: "Column added" })).toBe(r[0]!.querySelector(".ah-entity__key > span"));
    expect(screen.getByRole("img", { name: "Column removed" }).textContent).toBe("-");
    expect(screen.getByRole("img", { name: "Column changed" }).textContent).toBe("~");
    expect(css()).toMatch(/\.ah-entity__row--removed \.ah-entity__col \{[^}]*line-through/);
  });

  it("a keyed column that also has a diff keeps its key icon and names both: 'Foreign key, column added'", () => {
    const columns: Props["columns"] = [
      { name: "project_id", type: "uuid", key: "fk", diff: "added" },
      { name: "id", type: "uuid", key: "pk", diff: "removed" },
      { name: "plain_fk", type: "uuid", key: "fk" },
    ];
    const { container } = render(<EntityTable {...base()} columns={columns} />);
    const [fk, pk, plain] = rows(container.querySelector(".ah-entity") as HTMLElement);
    const keyOf = (r: HTMLElement) => r.querySelector(".ah-entity__key svg.ah-icon") as SVGElement;
    expect(drawn(keyOf(fk!).innerHTML)).toEqual(iconPaths("link"));
    expect(keyOf(fk!).getAttribute("aria-label")).toBe("Foreign key, column added");
    expect(fk!.className).toContain("ah-entity__row--added");
    expect(fk!.querySelector(".ah-entity__key")!.textContent).toBe("");
    expect(keyOf(pk!).getAttribute("aria-label")).toBe("Primary key, column removed");
    expect(keyOf(plain!).getAttribute("aria-label")).toBe("Foreign key");
    expect(screen.getByRole("img", { name: "Foreign key, column added" })).toBe(keyOf(fk!));
  });

  it("more > 0 adds a last row '+14 more columns'; more = 0 adds none", () => {
    const { container, rerender } = render(<EntityTable {...base()} more={14} />);
    let r = rows(container.querySelector(".ah-entity") as HTMLElement);
    expect(r).toHaveLength(4);
    expect(r[3]!.textContent).toBe("+14 more columns");
    rerender(<EntityTable {...base()} more={0} />);
    r = rows(container.querySelector(".ah-entity") as HTMLElement);
    expect(r).toHaveLength(3);
    expect(container.textContent).not.toContain("more");
  });

  it("planned is a dashed class and a word; tag is one word in the header; selected and dimmed are classes", () => {
    const { container, rerender } = render(<EntityTable {...base()} />);
    const t = () => container.querySelector(".ah-entity") as HTMLElement;
    expect(t().className).not.toMatch(/--planned|--selected|--dimmed/);
    expect(t().querySelector(".ah-tag")).toBeNull();
    rerender(<EntityTable {...base()} state="planned" tag="planned" selected dimmed />);
    expect(t().className).toContain("ah-entity--planned");
    expect(t().className).toContain("ah-entity--selected");
    expect(t().className).toContain("ah-entity--dimmed");
    expect(t().querySelector(".ah-entity__head > .ah-tag")!.textContent).toBe("planned");
    expect(t().getAttribute("aria-label")).toBe("Table facts, planned");
    expect(t().getAttribute("aria-current")).toBe("true");
  });

  it("the row count is a badge after the name, the end mark sits in the header", () => {
    const { container } = render(<EntityTable {...base()} count={1204} end={<span className="x-end">+</span>} />);
    const head = container.querySelector(".ah-entity__head")!;
    expect(head.querySelector(".ah-badge")!.getAttribute("aria-label")).toBe("1204 rows");
    expect(head.querySelector(".x-end")).not.toBeNull();
  });

  it("the row count is '1 row' for one and 'N rows' for the rest, 0 included", () => {
    const label = (n: number) =>
      render(<EntityTable {...base()} count={n} />)
        .container.querySelector(".ah-badge")!
        .getAttribute("aria-label");
    expect(label(1)).toBe("1 row");
    expect(label(0)).toBe("0 rows");
    expect(label(2)).toBe("2 rows");
  });

  it("icon replaces the table icon in the header; the default is table", () => {
    const head = (el: React.ReactElement) => render(el).container.querySelector(".ah-entity__head > svg.ah-icon") as SVGElement;
    const iconPaths16 = (name: string) => drawn(icons[name]![16]![1]);
    expect(drawn(head(<EntityTable {...base()} />).innerHTML)).toEqual(iconPaths16("table"));
    expect(drawn(head(<EntityTable {...base()} icon="folder" />).innerHTML)).toEqual(iconPaths16("folder"));
    expect(iconPaths16("folder")).not.toEqual(iconPaths16("table"));
  });

  it("a column title is the tooltip of its row, and only of that row", () => {
    const columns: Props["columns"] = [
      { name: "id", type: "uuid", key: "pk", title: "The fact's id" },
      { name: "body", type: "text" },
    ];
    const { container } = render(<EntityTable {...base()} columns={columns} />);
    const [a, b] = rows(container.querySelector(".ah-entity") as HTMLElement);
    expect(a!.getAttribute("title")).toBe("The fact's id");
    expect(b!.hasAttribute("title")).toBe(false);
  });

  it("tabIndex defaults to 0 and a canvas can pass -1 to keep one tab stop of its own", async () => {
    expect(
      render(<EntityTable {...base()} />)
        .container.querySelector(".ah-entity")!
        .getAttribute("tabindex"),
    ).toBe("0");
    const props = base();
    const { container } = render(<EntityTable {...props} tabIndex={-1} />);
    const table = container.querySelector(".ah-entity") as HTMLElement;
    expect(table.getAttribute("tabindex")).toBe("-1");
    table.focus(); // A script moves focus here; Tab never lands on it.
    await userEvent.keyboard("{Enter}");
    expect(props.onClick).toHaveBeenCalledTimes(1);
  });

  it("is one tab stop: only the table takes focus, and Enter or Space acts on it", async () => {
    const props = base();
    const { container } = render(<EntityTable {...props} more={3} />);
    const table = container.querySelector(".ah-entity") as HTMLElement;
    expect(table.getAttribute("tabindex")).toBe("0");
    expect(container.querySelectorAll("[tabindex], button, a, input")).toHaveLength(1);
    await userEvent.tab();
    expect(document.activeElement).toBe(table);
    await userEvent.keyboard("{Enter}");
    expect(props.onClick).toHaveBeenCalledTimes(1);
    await userEvent.keyboard(" ");
    expect(props.onClick).toHaveBeenCalledTimes(2);
    await userEvent.tab();
    expect(document.activeElement).toBe(document.body);
    fireEvent.click(table);
    expect(props.onClick).toHaveBeenCalledTimes(3);
  });

  it("a click on a column acts on the table, not on a row", () => {
    const props = base();
    render(<EntityTable {...props} />);
    fireEvent.click(screen.getByText("project_id"));
    expect(props.onClick).toHaveBeenCalledTimes(1);
  });
});

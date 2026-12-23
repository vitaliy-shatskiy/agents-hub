import type { GraphLayout, SelectedLayout } from "../types";

const esc = (s: string) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

/** A standalone SVG of a layout (and, given, its selection phase) for reviewing a golden by eye. */
export function toSvg(l: GraphLayout, selected?: SelectedLayout): string {
  const out: string[] = [
    `<svg xmlns="http://www.w3.org/2000/svg" width="${l.width}" height="${l.height}" viewBox="0 0 ${l.width} ${l.height}" font-family="sans-serif" font-size="11">`,
    `<rect x="0" y="0" width="${l.width}" height="${l.height}" fill="#fafafa"/>`,
  ];
  for (const g of l.groups) {
    out.push(`<rect x="${g.box.x}" y="${g.box.y}" width="${g.box.w}" height="${g.box.h}" fill="none" stroke="#999" stroke-dasharray="4 2"/>`);
    out.push(`<rect x="${g.titleBox.x}" y="${g.titleBox.y}" width="${g.titleBox.w}" height="${g.titleBox.h}" fill="#eee" stroke="#999"/>`);
    out.push(`<text x="${g.titleBox.x + 6}" y="${g.titleBox.y + 14}">${esc(`${g.type} ${g.count}`)}</text>`);
  }
  const lines = selected ? selected.lines : l.lines.filter((x) => !x.capped).map((x) => ({ ...x, tone: "strong" as const }));
  const colour = { strong: "#333", dimmed: "#bbb", selected: "#1f6feb" };
  for (const line of lines) {
    const pts = line.points.map(([x, y]) => `${x + 0.5},${y + 0.5}`).join(" ");
    out.push(`<polyline points="${pts}" fill="none" stroke="${colour[line.tone]}" stroke-width="1"${line.planned ? ' stroke-dasharray="3 3"' : ""}/>`);
  }
  for (const n of l.nodes) {
    const fill = n.kind === "node" ? "#fff" : "#f0f0ff";
    out.push(`<rect x="${n.box.x}" y="${n.box.y}" width="${n.box.w}" height="${n.box.h}" fill="${fill}" stroke="${n.current ? "#000" : "#666"}"${n.current ? ' stroke-width="2"' : ""}/>`);
    const label = n.kind === "node" ? n.id : `${n.id} (${n.count ?? 0})`;
    out.push(`<text x="${n.box.x + 6}" y="${n.box.y + 20}">${esc(label)}</text>`);
  }
  for (const lab of selected?.labels ?? []) {
    out.push(`<rect x="${lab.box.x}" y="${lab.box.y}" width="${lab.box.w}" height="${lab.box.h}" fill="#fff" stroke="#1f6feb"/>`);
    out.push(`<text x="${lab.box.x + 6}" y="${lab.box.y + 14}">${esc(lab.text)}</text>`);
  }
  out.push("</svg>");
  return `${out.join("\n")}\n`;
}

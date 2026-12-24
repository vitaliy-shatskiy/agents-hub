/** TOON as the hub writes it (C# `AgentsHub.Formats.Toon`): a bare key or a quoted one, values quoted only where they must be. */
const bareKey = /^[A-Za-z_][A-Za-z0-9_.]*$/;
const numberLike = /^[+-]?[0-9]+(?:\.[0-9]+)?(?:e[+-]?[0-9]+)?$/i;
/** Colon, quote, backslash, brackets, braces, the comma delimiter and U+0000-U+001F. */
const special = (s: string) => /[:"\\[\]{},]/.test(s) || [...s].some((c) => c < " ");

export type Cell = string | number | boolean | null;

function quote(s: string): string {
  let q = '"';
  for (const c of s) {
    if (c === "\\") q += "\\\\";
    else if (c === '"') q += '\\"';
    else if (c === "\n") q += "\\n";
    else if (c === "\r") q += "\\r";
    else if (c === "\t") q += "\\t";
    else if (c < " ") q += `\\u${c.charCodeAt(0).toString(16).padStart(4, "0")}`;
    else q += c;
  }
  return q + '"';
}

const needsQuotes = (s: string) => s.length === 0 || /^[ \t\-#]/.test(s) || /[ \t]$/.test(s) || s === "true" || s === "false" || s === "null" || numberLike.test(s) || special(s);

export function scalar(v: Cell): string {
  if (v === null) return "null";
  if (typeof v === "boolean") return v ? "true" : "false";
  if (typeof v === "number") return Number.isFinite(v) ? String(v) : quote(String(v));
  return needsQuotes(v) ? quote(v) : v;
}

const key = (k: string) => (bareKey.test(k) ? k : quote(k));

export const line = (k: string, v: Cell): string => `${key(k)}: ${scalar(v)}\n`;

export function table(name: string, fields: readonly string[], rows: readonly (readonly Cell[])[]): string {
  let s = `${key(name)}[${rows.length}]{${fields.map(key).join(",")}}:\n`;
  for (const r of rows) {
    if (r.length !== fields.length) throw new RangeError(`a ${name} row has ${r.length} cells for ${fields.length} fields`);
    s += `  ${r.map(scalar).join(",")}\n`;
  }
  return s;
}

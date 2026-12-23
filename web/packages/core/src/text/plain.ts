/** Marks a backslash may escape (CommonMark: any ASCII punctuation). */
const escapable = /\\([!-/:-@[-`{-~])/g;
/** A placeholder for text no later pass may touch: a private-use character around its index. */
const hold = (i: number) => `\uE000${i}\uE001`;

/** `[text](target)` and `![alt](target)` replaced by their text; the target's parentheses are balanced. */
function unlink(s: string): string {
  let out = "";
  let i = 0;
  while (i < s.length) {
    const open = s.indexOf("[", i);
    if (open < 0) break;
    const close = s.indexOf("](", open);
    if (close < 0 || s.slice(open + 1, close).includes("[")) {
      out += s.slice(i, open + 1);
      i = open + 1;
      continue;
    }
    let depth = 1;
    let j = close + 2;
    for (; j < s.length && depth > 0; j++) {
      if (s[j] === "(") depth++;
      else if (s[j] === ")") depth--;
    }
    if (depth > 0) {
      out += s.slice(i, open + 1);
      i = open + 1;
      continue;
    }
    const bang = open > i && s[open - 1] === "!" ? 1 : 0;
    out += s.slice(i, open - bang) + s.slice(open + 1, close);
    i = j;
  }
  return out + s.slice(i);
}

/** Markdown as one plain line for a preview: the marks go, the words stay; code keeps its text. */
export function plainText(md: string): string {
  const held: string[] = [];
  const keep = (text: string) => hold(held.push(text) - 1);
  let fenced = false;
  const lines: string[] = [];
  for (const line of md.split(/\r?\n/)) {
    if (/^\s*(```|~~~)/.test(line)) {
      fenced = !fenced;
      continue;
    }
    lines.push(fenced ? keep(line) : line.replace(/^\s{0,3}(#{1,6}\s+|>\s?|[-*+]\s+(\[[ xX]\]\s+)?|\d+[.)]\s+)/, ""));
  }
  const text = unlink(
    lines
      .join(" ")
      .replace(/`([^`]*)`/g, (_, code: string) => keep(code))
      .replace(escapable, (_, mark: string) => keep(mark)),
  )
    .replace(/(\*\*|__)(?=\S)(.+?)(?<=\S)\1/g, "$2")
    .replace(/(^|[^\w*])\*(?=\S)(.+?)(?<=\S)\*(?!\w)/g, "$1$2")
    .replace(/(^|[^\w])_(?=\S)(.+?)(?<=\S)_(?!\w)/g, "$1$2")
    .replace(/~~(?=\S)(.+?)(?<=\S)~~/g, "$1");
  // the held text back, then one line
  return text
    .replace(/\uE000(\d+)\uE001/g, (_, i: string) => held[Number(i)] as string)
    .replace(/\s+/g, " ")
    .trim();
}

export type DiffMark = "added" | "removed" | "changed";

type Step = { side: "both" | "a" | "b"; text: string };

function steps(a: string, b: string): Step[] {
  const x = a.split("\n");
  const y = b.split("\n");
  const n = x.length;
  const m = y.length;
  const table: number[][] = Array.from({ length: n + 1 }, () => new Array<number>(m + 1).fill(0));
  for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--) table[i]![j] = x[i] === y[j] ? table[i + 1]![j + 1]! + 1 : Math.max(table[i + 1]![j]!, table[i]![j + 1]!);
  const out: Step[] = [];
  let i = 0;
  let j = 0;
  while (i < n && j < m) {
    if (x[i] === y[j]) {
      out.push({ side: "both", text: x[i]! });
      i++;
      j++;
    } else if (table[i + 1]![j]! >= table[i]![j + 1]!) out.push({ side: "a", text: x[i++]! });
    else out.push({ side: "b", text: y[j++]! });
  }
  while (i < n) out.push({ side: "a", text: x[i++]! });
  while (j < m) out.push({ side: "b", text: y[j++]! });
  return out;
}

export function lineMarks(a: string, b: string): [Record<number, DiffMark>, Record<number, DiffMark>] {
  const da: Record<number, DiffMark> = {};
  const db: Record<number, DiffMark> = {};
  let i = 0;
  let j = 0;
  for (const s of steps(a, b)) {
    if (s.side === "both") {
      i++;
      j++;
    } else if (s.side === "a") da[++i] = "changed";
    else db[++j] = "changed";
  }
  return [da, db];
}

export function unifiedDiff(from: string, to: string): { text: string; mark?: DiffMark }[] {
  return steps(from, to).map((s) => (s.side === "both" ? { text: s.text } : { text: s.text, mark: s.side === "a" ? "removed" : "added" }));
}

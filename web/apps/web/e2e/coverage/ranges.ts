/** V8 block coverage of one script (Playwright's JSCoverage functions) -> the executed character ranges [start, end), sorted and
 * merged. V8 ranges nest: an inner range overrides its outer one (an uncalled function inside a run module, a skipped branch). */
export type V8Function = { ranges: { startOffset: number; endOffset: number; count: number }[] };

export function executedRanges(functions: V8Function[]): [number, number][] {
  const all = functions.flatMap((f) => f.ranges).sort((a, b) => a.startOffset - b.startOffset || b.endOffset - a.endOffset);
  const out: [number, number][] = [];
  const emit = (from: number, to: number, count: number) => {
    if (to <= from || count <= 0) return;
    const last = out[out.length - 1];
    if (last && last[1] >= from) last[1] = Math.max(last[1], to);
    else out.push([from, to]);
  };
  const stack: { startOffset: number; endOffset: number; count: number }[] = [];
  let cursor = 0;
  for (const r of all) {
    for (let top = stack[stack.length - 1]; top && top.endOffset <= r.startOffset; top = stack[stack.length - 1]) {
      emit(cursor, top.endOffset, top.count);
      cursor = Math.max(cursor, top.endOffset);
      stack.pop();
    }
    const top = stack[stack.length - 1];
    if (top) emit(cursor, r.startOffset, top.count);
    cursor = Math.max(cursor, r.startOffset);
    stack.push(r);
  }
  for (let top = stack.pop(); top; top = stack.pop()) {
    emit(cursor, top.endOffset, top.count);
    cursor = Math.max(cursor, top.endOffset);
  }
  return out;
}

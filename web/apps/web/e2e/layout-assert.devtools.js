// Layout checks of the drawn graph diagram, plain JavaScript so the same file can be pasted into a DevTools console: run
// `layoutProblems()`; `[]` means no problem.
/* exported layoutProblems */

/**
 * What is wrong with the drawn `.ah-diagram`, one line per problem: intersecting boxes, covered or clipped labels, lines
 * through nodes, text under 11 px, a focus node hidden or under an overlay.
 * @returns {string[]}
 */
function layoutProblems() {
  const out = [];
  const diagram = document.querySelector(".ah-diagram");
  if (!diagram) return ["no .ah-diagram on the page"];
  const origin = diagram.getBoundingClientRect();
  const rectOf = (el, name) => {
    const r = el.getBoundingClientRect();
    return { x: r.left - origin.left, y: r.top - origin.top, w: r.width, h: r.height, name };
  };
  // interiors meet: touching edges (and half-pixel rounding) do not count
  const eps = 0.5;
  const meet = (a, b) => a.x + eps < b.x + b.w && b.x + eps < a.x + a.w && a.y + eps < b.y + b.h && b.y + eps < a.y + a.h;
  const show = (r) => `${r.name} [${Math.round(r.x)},${Math.round(r.y)} ${Math.round(r.w)}x${Math.round(r.h)}]`;

  const nodes = Array.from(diagram.querySelectorAll("[data-node]")).map((el) => rectOf(el, `node ${el.getAttribute("data-node")}`));
  for (let i = 0; i < nodes.length; i++) for (let j = i + 1; j < nodes.length; j++) if (meet(nodes[i], nodes[j])) out.push(`nodes overlap: ${show(nodes[i])} and ${show(nodes[j])}`);

  const titles = Array.from(diagram.querySelectorAll(".ah-group__title")).map((el) => rectOf(el, `group title "${el.textContent ?? ""}"`));
  const labelEls = Array.from(diagram.querySelectorAll("[data-label]"));
  const labels = labelEls.map((el) => rectOf(el, `label ${el.getAttribute("data-label")} "${el.textContent ?? ""}"`));
  labels.forEach((l, i) => {
    for (const n of nodes) if (meet(l, n)) out.push(`label over a node: ${show(l)} and ${show(n)}`);
    for (const t of titles) if (meet(l, t)) out.push(`label over a group title: ${show(l)} and ${show(t)}`);
    for (let j = i + 1; j < labels.length; j++) if (meet(l, labels[j])) out.push(`labels overlap: ${show(l)} and ${show(labels[j])}`);
    if (l.x < -eps || l.y < -eps || l.x + l.w > origin.width + eps || l.y + l.h > origin.height + eps) out.push(`label outside the diagram: ${show(l)}`);
    const el = labelEls[i];
    if (el.scrollWidth > el.clientWidth) out.push(`label text wider than its plate: ${show(l)} text ${el.scrollWidth} > plate ${el.clientWidth}`);
  });

  // lines: "M x y L x y ..." in the svg's coordinates, which sits on the diagram's origin (checked here, not assumed)
  const svg = diagram.querySelector("svg.ah-diagram__edges");
  const sx = svg ? svg.getBoundingClientRect().left - origin.left : 0;
  const sy = svg ? svg.getBoundingClientRect().top - origin.top : 0;
  // a segment through the box's interior: the box shrunk by 1 px (a line ends on the border, drawn on the half pixel)
  const crosses = (x1, y1, x2, y2, b) => {
    const minX = b.x + 1;
    const maxX = b.x + b.w - 1;
    const minY = b.y + 1;
    const maxY = b.y + b.h - 1;
    if (maxX <= minX || maxY <= minY) return false;
    // Liang-Barsky clipping: some part of the segment inside the open box
    let t0 = 0;
    let t1 = 1;
    const dx = x2 - x1;
    const dy = y2 - y1;
    for (const [p, q] of [
      [-dx, x1 - minX],
      [dx, maxX - x1],
      [-dy, y1 - minY],
      [dy, maxY - y1],
    ]) {
      if (p === 0) {
        if (q <= 0) return false;
        continue;
      }
      const r = q / p;
      if (p < 0) {
        if (r > t1) return false;
        if (r > t0) t0 = r;
      } else {
        if (r < t0) return false;
        if (r < t1) t1 = r;
      }
    }
    return t1 - t0 > 1e-9;
  };
  for (const path of Array.from(diagram.querySelectorAll("path.ah-edge"))) {
    const d = path.getAttribute("d") ?? "";
    const id = path.getAttribute("data-edge") ?? "?";
    const nums = (d.match(/-?\d+(\.\d+)?/g) ?? []).map(Number);
    if (!/^\s*M/.test(d) || /[^MLml0-9.\s,-]/.test(d) || nums.length < 4 || nums.length % 2 !== 0) {
      out.push(`line ${id}: a path this check cannot read: "${d}"`);
      continue;
    }
    for (let k = 0; k + 3 < nums.length; k += 2) {
      const x1 = nums[k] + sx;
      const y1 = nums[k + 1] + sy;
      const x2 = nums[k + 2] + sx;
      const y2 = nums[k + 3] + sy;
      for (const n of nodes) if (crosses(x1, y1, x2, y2, n)) out.push(`line ${id} runs through ${show(n)} (${x1},${y1} -> ${x2},${y2})`);
    }
  }

  // the focus node is visible and under none of the canvas's overlays (page coordinates: overlays do not scroll)
  const focus = diagram.querySelector(".ah-node--current");
  const scroller = diagram.closest("[data-graph-canvas]");
  if (focus && scroller) {
    const pageRect = (el, name) => {
      const r = el.getBoundingClientRect();
      return { x: r.left, y: r.top, w: r.width, h: r.height, name };
    };
    const f = pageRect(focus, `focus ${focus.getAttribute("data-node") ?? focus.closest("[data-node]")?.getAttribute("data-node") ?? "?"}`);
    const s = scroller.getBoundingClientRect();
    const seen = { x: s.left + scroller.clientLeft, y: s.top + scroller.clientTop, w: scroller.clientWidth, h: scroller.clientHeight, name: "the canvas's visible part" };
    if (f.x < seen.x - eps || f.y < seen.y - eps || f.x + f.w > seen.x + seen.w + eps || f.y + f.h > seen.y + seen.h + eps) out.push(`focus outside the canvas's visible part: ${show(f)} not inside ${show(seen)}`);
    const stage = scroller.parentElement ?? scroller;
    for (const el of Array.from(stage.querySelectorAll(".ah-legend, .ah-minimap, .ah-zoom, [data-graph-changed]"))) {
      const o = pageRect(el, `overlay ${(el.getAttribute("class") ?? "").split(" ")[0]}`);
      if (o.w > 0 && o.h > 0 && meet(f, o)) out.push(`focus under an overlay: ${show(f)} and ${show(o)}`);
    }
  }

  const walker = document.createTreeWalker(diagram, NodeFilter.SHOW_TEXT);
  for (let t = walker.nextNode(); t; t = walker.nextNode()) {
    const text = (t.textContent ?? "").trim();
    const parent = t.parentElement;
    if (!text || !parent) continue;
    const size = parseFloat(getComputedStyle(parent).fontSize);
    if (!(size >= 11)) out.push(`text "${text.slice(0, 40)}" is ${size} px (< 11)`);
  }
  return out;
}

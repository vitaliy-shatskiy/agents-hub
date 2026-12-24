// Draws the README's hero, how-it-works diagram and feature icons, light and dark, and ../social-preview.png: node docs/media/draw.mjs
import { readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { join } from "node:path";

const OUT = import.meta.dirname;
const css = readFileSync(join(OUT, "..", "..", "web", "design-system", "tokens.css"), "utf8");

/** The design tokens of one theme, with every var() resolved. */
function tokens(theme) {
  const values = {};
  for (const [, selector, body] of css.matchAll(/^((?::root|\[data-theme)[^{]*)\{([^}]*)\}/gm)) {
    if (selector.includes("data-theme") && !selector.includes(`"${theme}"`)) continue;
    for (const [, name, value] of body.matchAll(/--([\w-]+):\s*([^;]+);/g)) values[name] = value;
  }
  const resolve = (name) => {
    if (values[name] === undefined) throw new Error(`tokens.css has no --${name} for ${theme}`);
    return values[name].replace(/var\(--([\w-]+)\)/g, (_, inner) => resolve(inner));
  };
  return resolve;
}

/** `t` gives a token. The README shows these drawings at two thirds of their size, so no text is under 18. */
function pen(t) {
  const fonts = { sans: t("font-sans"), mono: t("font-mono") };
  const radius = parseInt(t("radius-xl"));
  const attribute = (s) => s.replaceAll('"', "&quot;");
  const path = (points) => `M${points.map((p) => p.join(" ")).join(" L")}`;
  const text = (x, y, s, { size = 18, fill = "text", weight = 400, font = "sans", anchor = "start" } = {}) =>
    `<text x="${x}" y="${y}" font-family="${attribute(fonts[font])}" font-size="${size}" font-weight="${weight}" fill="${t(fill)}" text-anchor="${anchor}">${s}</text>`;
  const box = (x, y, w, h, { fill = "bg-island", stroke = "border", dash } = {}) =>
    `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${radius}" fill="${t(fill)}" stroke="${t(stroke)}" stroke-width="1.5"${dash ? ` stroke-dasharray="${dash}"` : ""}/>`;
  const line = (points, dash) => `<path d="${path(points)}" fill="none" stroke="${t("border-contrast")}" stroke-width="2"${dash ? ` stroke-dasharray="${dash}"` : ""}/>`;
  const arrow = (points, dash) => {
    const [[x1, y1], [x2, y2]] = points.slice(-2);
    const angle = (Math.atan2(y2 - y1, x2 - x1) * 180) / Math.PI;
    return `${line(points, dash)}<path d="M-11 -6 L0 0 L-11 6 Z" fill="${t("border-contrast")}" transform="translate(${x2} ${y2}) rotate(${angle})"/>`;
  };
  const card = (w, h, body) => `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">
<defs><pattern id="dots" width="16" height="16" patternUnits="userSpaceOnUse"><circle cx="8" cy="8" r="1" fill="${t("border-subtle")}"/></pattern></defs>
<rect x="0.75" y="0.75" width="${w - 1.5}" height="${h - 1.5}" rx="${radius * 1.6}" fill="${t("bg-island")}" stroke="${t("border")}" stroke-width="1.5"/>
<rect x="2" y="2" width="${w - 4}" height="${h - 4}" rx="${radius * 1.5}" fill="url(#dots)"/>
${body.join("\n")}
</svg>
`;
  return { text, box, arrow, line, card };
}

/** Stroke glyphs on a 96 px tile. */
const glyphs = {
  tasks: `<rect x="26" y="26" width="44" height="44" rx="6"/><path d="M37 48 L45 56 L60 40"/>`,
  facts: `<path d="M32 24 H64 V72 L48 60 L32 72 Z"/><path d="M41 36 H55 M41 45 H55"/>`,
  search: `<circle cx="44" cy="44" r="17"/><path d="M57 57 L71 71"/>`,
  graph: `<circle cx="30" cy="48" r="8"/><circle cx="65" cy="30" r="8"/><circle cx="65" cy="66" r="8"/><path d="M37 44 L58 33.5 M37 52 L58 62.5"/>`,
  context: `<rect x="22" y="28" width="52" height="40" rx="6"/><path d="M32 41 L40 48 L32 55 M47 56 H62"/>`,
  site: `<rect x="22" y="26" width="52" height="44" rx="6"/><path d="M22 39 H74 M30 32.5 h1 M38 32.5 h1"/>`,
};
const strokes = (t, name, width) => `<g fill="none" stroke="${t("text-link")}" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round">${glyphs[name]}</g>`;
const icon = (t, name) => `<svg xmlns="http://www.w3.org/2000/svg" width="96" height="96" viewBox="0 0 96 96">
<rect width="96" height="96" rx="${2 * parseInt(t("radius-xl"))}" fill="${t("info-bg")}"/>
${strokes(t, name, 4)}
</svg>
`;
const glyphAt = (t, name, x, y, size) => `<g transform="translate(${x} ${y}) scale(${size / 96})">${strokes(t, name, 5)}</g>`;

const soft = { fill: "text-secondary" };
const softMiddle = { fill: "text-secondary", anchor: "middle" };
const DASH = "7 6";

/** Sessions, the hub, the next session: 660 x 272 at 588, 64. */
function memory(t) {
  const { text, box, arrow, line } = pen(t);
  const sessions = ["closes a task", "notes a cause", "stores a fact"].flatMap((what, i) => {
    const y = 64 + i * 100;
    return [box(588, y, 172, 72, { fill: "bg-window" }), text(606, y + 30, "Agent session", { weight: 600 }), text(606, y + 55, what, soft)];
  });
  const kept = [
    ["tasks", "Tasks"],
    ["facts", "Facts"],
    ["graph", "Map of the code"],
  ].flatMap(([name, label], i) => {
    const y = 124 + i * 70;
    return [box(836, y, 198, 54), glyphAt(t, name, 842, y + 9, 36), text(882, y + 33, label)];
  });
  const bracket = [
    [760, 100],
    [790, 100],
    [790, 300],
    [760, 300],
  ];
  const right = (from, to) => [
    [from, 200],
    [to, 200],
  ];
  return [
    ...sessions,
    line(bracket),
    arrow(right(760, 820)),
    box(820, 64, 230, 272, { fill: "selection", stroke: "accent" }),
    text(935, 102, "Agents Hub", { size: 22, weight: 700, anchor: "middle" }),
    ...kept,
    arrow(right(1050, 1092)),
    box(1092, 146, 156, 108, { fill: "success-bg", stroke: "success" }),
    text(1170, 178, "Next session", { size: 20, weight: 700, anchor: "middle" }),
    text(1170, 207, "starts knowing", softMiddle),
    text(1170, 232, "what was learned", softMiddle),
  ];
}

/** The command to begin with. */
const prompt = ({ box, text }, x, y) => [box(x, y, 218, 48, { fill: "bg-window" }), text(x + 20, y + 31, "&gt;", { size: 21, font: "mono", fill: "text-link", weight: 700 }), text(x + 46, y + 31, "aghub ready", { size: 21, font: "mono" })];

function hero(t) {
  const { text, card } = pen(t);
  return card(1280, 400, [
    text(56, 154, "Agents Hub", { size: 76, weight: 700 }),
    text(58, 214, "Your coding agents forget everything", { size: 25, weight: 600 }),
    text(58, 250, "between sessions. Agents Hub remembers.", { size: 25, weight: 600 }),
    ...prompt(pen(t), 58, 286),
    ...memory(t),
  ]);
}

/** The image GitHub shows where the repository is linked. */
function social(t) {
  const { text, card } = pen(t);
  return card(1280, 640, [
    text(60, 128, "Agents Hub", { size: 92, weight: 700 }),
    text(64, 192, "Your coding agents forget everything between sessions.", { size: 35, weight: 600 }),
    text(64, 238, "Agents Hub remembers.", { size: 35, weight: 600 }),
    ...["A task tracker,", "a memory and", "a map of the code", "on your Windows PC"].map((s, i) => text(64, 338 + i * 38, s, { size: 27, ...soft })),
    `<g transform="translate(64 510) scale(1.25)">${prompt(pen(t), 0, 0).join("")}</g>`,
    `<g transform="translate(-388 178) scale(1.28)">${memory(t).join("")}</g>`,
  ]);
}

/** GitHub takes no SVG as the social preview. The browser is the one of the browser tests. */
async function writePng(svg, file) {
  const { chromium } = createRequire(join(OUT, "..", "..", "web", "apps", "web", "package.json"))("@playwright/test");
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 1280, height: 640 } });
    await page.setContent(`<body style="margin:0">${svg}</body>`);
    await page.screenshot({ path: file, omitBackground: true });
  } finally {
    await browser.close();
  }
}

function howItWorks(t) {
  const { text, box, arrow, card } = pen(t);
  const part = (x, y, w, h, title, detail, { font, ...options } = {}) => [
    box(x, y, w, h, { fill: "bg-window", ...options }),
    text(x + w / 2, y + h / 2 - 5, title, { size: 21, weight: 700, anchor: "middle", font }),
    text(x + w / 2, y + h / 2 + 22, detail, softMiddle),
  ];
  const across = (from, to, y, dash) =>
    arrow(
      [
        [from, y],
        [to, y],
      ],
      dash,
    );
  const queued = [
    [464, 264],
    [464, 312],
  ];
  return card(1280, 540, [
    text(48, 52, "Your Windows PC", { size: 21, weight: 700 }),
    text(1232, 52, "Nothing listens on the network", { fill: "text-secondary", anchor: "end" }),
    ...part(48, 88, 214, 176, "Coding agents", "Claude Code, others"),
    ...part(336, 88, 256, 80, "Claude Code hooks", "context for the session"),
    ...part(336, 184, 256, 80, "aghub", "the command for any agent", { font: "mono" }),
    ...part(336, 312, 256, 80, "Queue file", "while the service is down", { dash: DASH }),
    ...part(48, 428, 214, 80, "Your browser", "the web site"),
    box(752, 88, 236, 420, { fill: "selection", stroke: "accent" }),
    text(870, 262, "Windows service", { size: 23, weight: 700, anchor: "middle" }),
    text(870, 294, "tasks, facts, search,", { anchor: "middle" }),
    text(870, 319, "graph, Atlas, web site", { anchor: "middle" }),
    text(870, 354, "runs as its own account", { anchor: "middle" }),
    ...part(1068, 248, 164, 100, "SQLite", "one database"),
    across(262, 336, 128),
    across(262, 336, 224),
    across(592, 752, 128),
    text(668, 118, "named pipe", softMiddle),
    across(592, 752, 224),
    text(668, 214, "named pipe", softMiddle),
    arrow(queued, DASH),
    across(592, 752, 352, DASH),
    text(668, 342, "replayed later", softMiddle),
    across(262, 752, 468),
    text(507, 458, "localhost only, signed in with a passkey", softMiddle),
    across(988, 1068, 298),
  ]);
}

for (const theme of ["light", "dark"]) {
  const t = tokens(theme);
  const write = (name, svg) => writeFileSync(join(OUT, `${name}-${theme}.svg`), svg);
  write("hero", hero(t));
  write("how-it-works", howItWorks(t));
  for (const name of Object.keys(glyphs)) write(`feature-${name}`, icon(t, name));
}
await writePng(social(tokens("dark")), join(OUT, "..", "social-preview.png"));

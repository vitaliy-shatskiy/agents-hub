#!/usr/bin/env node
// Builds the Playwright coverage map: per spec and per visited route, the repository lines its Chromium JS coverage
// executed, source-mapped from the built bundles.
//   node e2e/coverage/build-map.mjs --run [--out <map.json>]
//   node e2e/coverage/build-map.mjs --raw <dir> --web-root <dir> [--out <map.json>] [--allow-dirty]
// An uncommitted web source change refuses the build unless --allow-dirty. A spec that failed or never ran is left out
// of the map, so a selector always runs it.
// Out: --out, else $AGENTSHUB_PW_MAP, else %LOCALAPPDATA%/agentshub-affected/pw-map.json.
// Exit 0 written, 1 the run or the map failed, 2 did not run.
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, renameSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const appDir = resolve(here, "../..");
const repoDefault = resolve(appDir, "../../..");

export function defaultOut(env = process.env) {
  if (env.AGENTSHUB_PW_MAP) return env.AGENTSHUB_PW_MAP;
  return join(env.LOCALAPPDATA ?? join(env.HOME ?? env.USERPROFILE ?? ".", ".local", "share"), "agentshub-affected", "pw-map.json");
}

const B64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
const B64V = new Map([...B64].map((c, i) => [c, i]));

/** Source map v3 `mappings` -> segments [genLine, genCol, srcIdx, origLine] (0-based), in generated order; name-only segments dropped. */
/** One `mappings` segment -> its VLQ fields (relative values). */
function decodeSegment(seg) {
  const v = [];
  let value = 0,
    shift = 0;
  for (const ch of seg) {
    const d = B64V.get(ch);
    if (d === undefined) throw new Error(`bad VLQ character '${ch}'`);
    value += (d & 31) << shift;
    if (d & 32) shift += 5;
    else {
      v.push(value & 1 ? -(value >>> 1) : value >>> 1);
      value = 0;
      shift = 0;
    }
  }
  return v;
}

export function decodeMappings(mappings) {
  const out = [];
  let src = 0,
    oLine = 0;
  let line = 0;
  for (const group of mappings.split(";")) {
    let col = 0;
    if (group) {
      for (const seg of group.split(",")) {
        if (!seg) continue;
        const v = decodeSegment(seg);
        col += v[0];
        if (v.length >= 4) {
          src += v[1];
          oLine += v[2];
          out.push([line, col, src, oLine]);
        }
      }
    }
    line++;
  }
  return out;
}

function lineStarts(text) {
  const s = [0];
  for (let i = 0; i < text.length; i++) if (text.charCodeAt(i) === 10) s.push(i + 1);
  return s;
}

export function mergeRanges(ranges) {
  const sorted = [...ranges].sort((a, b) => a[0] - b[0]);
  const out = [];
  for (const [a, b] of sorted) {
    const last = out[out.length - 1];
    if (last && last[0] <= a && a <= last[1]) last[1] = Math.max(last[1], b);
    else out.push([a, b]);
  }
  return out;
}

/** Sorted line numbers -> [[from, to], ...] inclusive. */
export function toLineRanges(lines) {
  const s = [...lines].sort((a, b) => a - b);
  const out = [];
  for (const n of s) {
    const last = out[out.length - 1];
    if (last && n <= last[1] + 1) last[1] = Math.max(last[1], n);
    else out.push([n, n]);
  }
  return out;
}

/** A served bundle: its text from the web root, its source map, each segment's offset and repository file. null = unmapped. */
export function loadBundle(url, webRoot, repoRoot) {
  let path;
  try {
    path = join(webRoot, decodeURIComponent(new URL(url).pathname));
  } catch {
    return { why: "not a URL" };
  }
  if (!existsSync(path) || !/\.m?js$/.test(path)) return { why: "no bundle file in the web root" };
  const text = readFileSync(path, "utf8");
  let map;
  const ref = [...text.matchAll(/\/\/[#@] sourceMappingURL=(\S+)/g)].pop()?.[1];
  try {
    if (ref?.startsWith("data:")) map = JSON.parse(Buffer.from(ref.slice(ref.indexOf(",") + 1), "base64").toString("utf8"));
    else {
      const mp = ref ? resolve(dirname(path), ref) : `${path}.map`;
      if (!existsSync(mp)) return { why: "no source map", text };
      map = JSON.parse(readFileSync(mp, "utf8"));
      map.__dir = dirname(mp);
    }
  } catch (e) {
    return { why: `source map unreadable: ${e.message}`, text };
  }
  const mapDir = map.__dir ?? dirname(path);
  const files = (map.sources ?? []).map((s) => {
    // a URL scheme (virtual:, webpack:) is no file; a drive letter (B:/...) is an absolute path
    if (!s || s.startsWith("\0") || (/^[a-z][a-z0-9+.-]+:/i.test(s) && !/^file:/i.test(s))) return null;
    const abs = s.startsWith("file:") ? fileURLToPath(s) : resolve(mapDir, map.sourceRoot ?? "", s);
    const rel = relative(repoRoot, abs).replaceAll("\\", "/");
    if (rel.startsWith("..") || /^[a-z]:/i.test(rel) || rel.includes("node_modules/") || !rel.startsWith("web/")) return null;
    return rel;
  });
  const starts = lineStarts(text);
  const segs = decodeMappings(map.mappings ?? "");
  const offsets = new Float64Array(segs.length);
  segs.forEach((g, i) => (offsets[i] = (starts[g[0]] ?? Infinity) + g[1]));
  return { text, files, segs, offsets };
}

function linesOf(bundle, ranges, acc) {
  const { offsets, segs, files } = bundle;
  for (const [a, b] of ranges) {
    let lo = 0,
      hi = offsets.length;
    while (lo < hi) {
      const m = (lo + hi) >> 1;
      if (offsets[m] < a) lo = m + 1;
      else hi = m;
    }
    for (let i = lo; i < offsets.length && offsets[i] < b; i++) {
      const f = files[segs[i][2]];
      if (!f) continue;
      let set = acc.get(f);
      if (!set) acc.set(f, (set = new Set()));
      set.add(segs[i][3] + 1);
    }
  }
}

export function buildMap(records, { webRoot, repoRoot }) {
  const tests = new Map(); // spec -> failed?
  for (const r of records) if (r.t === "test") tests.set(r.spec, (tests.get(r.spec) ?? false) || r.status !== r.expected);
  // union the executed ranges per (spec, url) and per (route, url) first: one source-map walk each
  const bySpec = new Map(),
    byRoute = new Map(),
    lens = new Map();
  const add = (m, key, url, ranges) => {
    let u = m.get(key);
    if (!u) m.set(key, (u = new Map()));
    u.set(url, (u.get(url) ?? []).concat(ranges));
  };
  let takes = 0;
  for (const r of records) {
    if (r.t !== "take") continue;
    takes++;
    for (const c of r.cov) {
      if (!lens.has(c.url)) lens.set(c.url, new Set());
      lens.get(c.url).add(c.len);
      add(bySpec, r.spec, c.url, c.ranges);
      for (const route of r.routes) add(byRoute, route, c.url, c.ranges);
    }
  }
  const bundles = new Map(),
    unmapped = [];
  for (const [url, ls] of lens) {
    const b = loadBundle(url, webRoot, repoRoot);
    if (b.segs && [...ls].some((l) => l !== -1 && l !== b.text.length)) b.why = "the web root's bundle is not the one the run served";
    // one entry per bundle path: every batch serves it on its own port
    const at = (u) => (URL.canParse(u) ? new URL(u).pathname : u);
    if (!b.segs || b.why) {
      if (!unmapped.some((x) => at(x.url) === at(url))) unmapped.push({ url, why: b.why });
    } else bundles.set(url, b);
  }
  const project = (byKey) => {
    const out = {};
    for (const [key, urls] of [...byKey].sort((x, y) => (x[0] < y[0] ? -1 : 1))) {
      const acc = new Map();
      for (const [url, ranges] of urls) {
        const b = bundles.get(url);
        if (b) linesOf(b, mergeRanges(ranges), acc);
      }
      const files = {};
      for (const f of [...acc.keys()].sort()) files[f] = toLineRanges(acc.get(f));
      out[key] = files;
    }
    return out;
  };
  const failedSpecs = [...tests]
    .filter(([, failed]) => failed)
    .map(([s]) => s)
    .sort();
  const specsAll = project(bySpec);
  const specs = {};
  for (const [s, failed] of [...tests].sort((x, y) => (x[0] < y[0] ? -1 : 1))) if (!failed) specs[s] = specsAll[s] ?? {};
  return { specs, routes: project(byRoute), failedSpecs, unmappedBundles: unmapped, stats: { takes, bundles: lens.size, mapped: bundles.size } };
}

export function writeAtomic(path, text) {
  mkdirSync(dirname(path), { recursive: true });
  const tmp = `${path}.${process.pid}.tmp`;
  writeFileSync(tmp, text);
  renameSync(tmp, path);
}

export function readRaw(dir) {
  const out = [];
  for (const f of readdirSync(dir)
    .filter((n) => n.endsWith(".jsonl"))
    .sort())
    for (const line of readFileSync(join(dir, f), "utf8").split("\n")) if (line.trim()) out.push(JSON.parse(line));
  return out;
}

const git = (repo, ...a) => execFileSync("git", ["-C", repo, ...a], { encoding: "utf8", windowsHide: true }).trim();

function parse(argv) {
  const o = {};
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === "--run" || a === "--allow-dirty") o[a.slice(2)] = true;
    else if (["--raw", "--web-root", "--out", "--repo"].includes(a)) o[a.slice(2)] = argv[++i];
    else throw new Error(`unknown argument ${a}`);
  }
  return o;
}

function main() {
  let o;
  try {
    o = parse(process.argv.slice(2));
  } catch (e) {
    console.error(`build-map: ${e.message}`);
    return 2;
  }
  const repo = resolve(o.repo ?? repoDefault);
  const out = o.out ?? defaultOut();
  const dirty = git(repo, "status", "--porcelain", "--", "web/apps/web/src", "web/packages/core/src");
  if (dirty && !o["allow-dirty"]) {
    console.error("build-map: web sources have uncommitted changes, the map's lines would not be HEAD's (--allow-dirty records it)");
    return 2;
  }
  const head = git(repo, "rev-parse", "HEAD");
  const rootCommit = git(repo, "rev-list", "--max-parents=0", "HEAD").split(/\s+/).sort()[0];
  let raw = o.raw,
    webRoot = o["web-root"],
    runExit = 0;
  const sh = (cmd, args, opts = {}) => {
    console.log(`> ${cmd} ${args.join(" ")}`);
    return spawnSync(cmd, args, { stdio: "inherit", shell: process.platform === "win32", windowsHide: true, ...opts }).status ?? 1;
  };
  if (o.run) {
    const work = mkdtempSync(join(tmpdir(), "aghub-pw-map-"));
    raw = join(work, "raw");
    webRoot = join(work, "site");
    // the regular build first (the core packages, the design copy), then the app again with source maps into its own root
    if (sh("pnpm", ["--dir", join(repo, "web"), "build"]) !== 0) return 1;
    if (sh("pnpm", ["exec", "vite", "build", "--sourcemap", "--outDir", webRoot, "--emptyOutDir"], { cwd: appDir }) !== 0) return 1;
    runExit = sh("npx", ["playwright", "test", "--global-timeout=1800000"], { cwd: appDir, env: { ...process.env, AGHUB_E2E_COVERAGE: raw, AGHUB_E2E_WEBROOT: webRoot } });
    console.log(`playwright exit ${runExit}`);
  }
  if (!raw || !webRoot) {
    console.error("build-map: pass --run, or --raw and --web-root");
    return 2;
  }
  if (!existsSync(raw)) {
    console.error(`build-map: no raw coverage in ${raw}`);
    return 2;
  }
  const m = buildMap(readRaw(raw), { webRoot, repoRoot: repo });
  const map = { version: 1, repo: rootCommit, head, builtAt: new Date().toISOString(), dirty: !!dirty, ...m };
  writeAtomic(out, JSON.stringify(map));
  console.log(
    `build-map: ${Object.keys(map.specs).length} spec(s) mapped, ${map.failedSpecs.length} failed (left out), ${Object.keys(map.routes).length} route(s), bundles ${m.stats.mapped}/${m.stats.bundles} mapped, ${m.stats.takes} takes -> ${out}`,
  );
  for (const u of m.unmappedBundles) console.log(`  unmapped bundle ${u.url}: ${u.why}`);
  return runExit === 0 ? 0 : 1;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = main();

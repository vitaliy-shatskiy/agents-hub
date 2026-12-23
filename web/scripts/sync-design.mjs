// Copies the design system (web/design-system, edited by hand) into apps/web/src/design and keeps
// web/design.lock.json (source path -> SHA-256). The copies are never edited by hand (D102).
//   (no flag)  copy and rewrite the lock: after an edit in web/design-system
//   --copy     copy only when the lock matches the sources (the build)
//   --check    exit 1 when the lock differs from the sources or a copy differs from its source;
//              with no src/design at all (a fresh checkout) only the lock is checked
//   --root <dir>  the repository root (default: two levels above this script)
import { createHash } from "node:crypto";
import { cpSync, existsSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, relative, resolve } from "node:path";

const args = process.argv.slice(2);
const rootAt = args.indexOf("--root");
const root = rootAt >= 0 ? resolve(args[rootAt + 1]) : resolve(import.meta.dirname, "../..");
const mode = args.includes("--check") ? "check" : args.includes("--copy") ? "copy" : "sync";

const system = join(root, "web/design-system");
const target = join(root, "web/apps/web/src/design");
const lockFile = join(root, "web/design.lock.json");
const fonts = readdirSync(join(system, "fonts")).map((f) => `fonts/${f}`);
// source (relative to web/design-system) -> copy (relative to src/design); bundle.js is read only for its icon data (vite.config.ts)
const files = [["tokens.css", "tokens.css"], ["tailwind.theme.css", "tailwind.theme.css"], ["components/bundle.css", "bundle.css"], ["components/bundle.js", "bundle.js"], ...fonts.map((f) => [f, f])];

const key = (src) => relative(root, join(system, src)).replaceAll("\\", "/");
// Text (no NUL in the first 8000 bytes, git's own test) is hashed with LF endings, so the lock is
// the same on a CRLF and an LF checkout.
const hash = (path) => {
  const bytes = readFileSync(path);
  const binary = bytes.subarray(0, 8000).includes(0);
  const text = binary ? bytes : Buffer.from(bytes.toString("latin1").replaceAll("\r\n", "\n"), "latin1");
  return createHash("sha256").update(text).digest("hex");
};
const sources = Object.fromEntries(files.map(([src]) => [key(src), hash(join(system, src))]));
const lock = existsSync(lockFile) ? JSON.parse(readFileSync(lockFile, "utf8")) : {};
const lockStale = JSON.stringify(lock) !== JSON.stringify(sources);
const fail = (lines) => {
  for (const l of lines) console.error(l);
  process.exit(1);
};

if (mode === "check") {
  const problems = [];
  if (lockStale) problems.push("design.lock.json differs from web/design-system: run pnpm sync-design");
  if (existsSync(target))
    for (const [src, copy] of files) {
      const path = join(target, copy);
      if (!existsSync(path)) problems.push(`missing copy src/design/${copy}: run pnpm sync-design`);
      else if (!readFileSync(path).equals(readFileSync(join(system, src)))) problems.push(`src/design/${copy} differs from web/design-system/${src}`);
    }
  const expected = new Set(files.map(([, copy]) => copy));
  const walk = (dir) => readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? walk(join(dir, e.name)) : [relative(target, join(dir, e.name)).replaceAll("\\", "/")]));
  if (existsSync(target)) for (const f of walk(target)) if (!expected.has(f)) problems.push(`src/design/${f} has no source in web/design-system`);
  if (problems.length) fail(problems);
  console.log(existsSync(target) ? `design: ${files.length} files match the lock` : "design: lock matches; src/design not synced yet");
} else {
  if (mode === "copy" && lockStale) fail(["design.lock.json differs from web/design-system: run pnpm sync-design to copy the edited files"]);
  rmSync(target, { recursive: true, force: true });
  for (const [src, copy] of files) {
    mkdirSync(dirname(join(target, copy)), { recursive: true });
    cpSync(join(system, src), join(target, copy));
  }
  if (mode === "sync") writeFileSync(lockFile, JSON.stringify(sources, null, 2) + "\n");
  console.log(`design: ${files.length} files copied${mode === "sync" ? ", lock written" : ""}`);
}

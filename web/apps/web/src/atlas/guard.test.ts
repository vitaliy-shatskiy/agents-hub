import { readdirSync, readFileSync } from "node:fs";
import { join, posix, relative } from "node:path";
import { describe, expect, it } from "vitest";
import type { AtlasSelected, moved, Target, ViewWrite } from "@agentshub/core/atlas/selection";
import type { AtlasUrl } from "@agentshub/core/atlas/url";
import type { AtlasInspectorProps } from "./AtlasInspector";
import type { AtlasCanvasProps } from "./types";

// Two rules of the Atlas's address: a view never reads the selection off it (its URL type has no selection key), and
// only AtlasScreen.tsx meets the router (checked on every other file's imports).

type Same<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;
/** No selection key in a view's URL: with one back, this is not `never`. */
type SelectionKeysOfAView = Extract<keyof AtlasCanvasProps["url"], "node" | "row" | "col" | "step">;
export const aViewUrlHasNoSelectionKey: Same<SelectionKeysOfAView, never> = true;
export const selectionIsTheResolversAnswer: Same<AtlasCanvasProps["selection"], AtlasSelected | null> = true;
export const aViewWritesAChange: Same<Parameters<AtlasCanvasProps["onUrl"]>[0], ViewWrite> = true;
type AWholeAddressIsTaken = AtlasUrl extends Parameters<AtlasCanvasProps["onUrl"]>[0] ? true : false;
export const aViewCannotWriteAWholeAddress: AWholeAddressIsTaken = false;
type AWholeAddressIsABase = AtlasUrl extends ViewWrite["base"] ? true : false;
export const aWholeAddressIsNoBase: AWholeAddressIsABase = false;
type AMoveSelects = { node: string | null } extends Parameters<typeof moved>[2] ? true : false;
export const aMoveSelectsNothing: AMoveSelects = false;
type APartialAddressIsAMove = Partial<AtlasUrl> extends Parameters<typeof moved>[2] ? true : false;
export const aPartialAddressIsNoMove: APartialAddressIsAMove = false;
type ABareRefIsATarget = { at: "here"; node: string; reveal: null } extends Target ? true : false;
export const aBareRefIsNoTarget: ABareRefIsATarget = false;
export const theInspectorSelectsAnAnswer: Same<Parameters<AtlasInspectorProps["onSelect"]>[0], Target> = true;

/** Comments are stripped because a doc comment may name the router. */
const code = (text: string) => text.replace(/\/\*[\s\S]*?\*\//g, "").replace(/(^|[^:])\/\/.*$/gm, "$1");
export function imports(text: string): string[] {
  const forms = [/\bimport\s+(?:type\s+)?(?:[\w*${}\s,]+?\s+from\s+)?["']([^"']+)["']/g, /\bexport\s+(?:type\s+)?[\w*{}\s,]+?\s+from\s+["']([^"']+)["']/g, /\b(?:import|require)\(\s*["'`]([^"'`]+)["'`]\s*\)/g];
  return forms.flatMap((f) => [...code(text).matchAll(f)].map((m) => m[1] as string));
}
export function violations(text: string): string[] {
  const c = code(text);
  const out: string[] = [];
  for (const spec of imports(text)) if (/(^|\/)routes(\.tsx?)?$/.test(spec)) out.push(`imports the router (${spec})`);
  if (/\bhistory\s*[.[]|[.[]\s*["'`]?history\b/.test(c)) out.push("touches the browser's history");
  if (/(?<![\w$.])location\s*[.[=]|[.[]\s*["'`]?location\b(?!\$)/.test(c)) out.push("touches the browser's location");
  if (/<a\b[^>]*\bhref\s*=/.test(c)) out.push("builds a link (<a href>)");
  // A destructured or dotted read of a selection key off a URL is flagged here too.
  if (/\{[^{}=]*\b(?:node|row|col|step)\b[^{}=]*\}\s*=\s*(?:p\.|props\.)?url\b|\b(?:p\.|props\.)?url\.(?:node|row|col|step)\b/.test(c)) out.push("reads a selection key off the URL");
  return out;
}

/** `file` is the importing file's path under src; the result is a path under src or a package name. */
export function rootOf(spec: string, file: string): string {
  if (!spec.startsWith(".")) return spec.startsWith("@") ? spec.split("/").slice(0, 2).join("/") : (spec.split("/")[0] as string);
  return posix.normalize(posix.join(posix.dirname(file), spec));
}
/** The Atlas's import roots are pinned, so a module outside cannot re-export the router into it. shell/toasts and
 * graph/AsOfBar are allowed: they write no address (checked below). */
const allowedRoots: readonly (string | RegExp)[] = [/^atlas\//, /^ui\//, "shell/toasts", "graph/AsOfBar", "@agentshub/core", "react", "react-relay", "react-aria-components"];
const allowedIn: Readonly<Record<string, readonly string[]>> = {
  // The screen reads the shell's project list (a store, not the router).
  "atlas/AtlasScreen.tsx": ["routes", "state", "shell/screen", "shell/ProjectSwitcher", "tasks/TasksScreen", "tasks/WaitingIsland"],
  "atlas/useAtlas.ts": ["shell/changeBus"],
  "atlas/views/canvasStage.tsx": ["graph/graph.css"],
  "atlas/views/mountView.tsx": ["@testing-library/react"],
};
export function strays(text: string, file: string): string[] {
  return imports(text)
    .map((spec) => rootOf(spec, file))
    .filter((root) => !allowedRoots.some((a) => (typeof a === "string" ? a === root : a.test(root))) && !(allowedIn[file] ?? []).includes(root));
}
/** Casts that take a view around its types: `as unknown as`, `as any`, a cast to the whole address, and a cast to
 * `Target` anywhere in the Atlas. */
export function casts(text: string, everywhere = false): string[] {
  const c = code(text);
  const out: string[] = [];
  if (!everywhere && /\bas\s+unknown\s+as\b/.test(c)) out.push("casts through unknown (as unknown as)");
  if (!everywhere && /\bas\s+any\b/.test(c)) out.push("casts to any");
  if (!everywhere && /\bas\s+(?:Readonly<\s*)?AtlasUrl\b/.test(c)) out.push("casts to the whole address (as AtlasUrl)");
  if (/\bas\s+Target\b/.test(c)) out.push("casts to a Target");
  return out;
}

const src = join(import.meta.dirname, "..");
function sources(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const at = join(dir, e.name);
    if (e.isDirectory()) return e.name === "__generated__" ? [] : sources(at);
    return /\.tsx?$/.test(e.name) && !/\.test\.tsx?$/.test(e.name) ? [at] : [];
  });
}
const files = [...sources(join(src, "atlas")), ...sources(join(src, "ui", "atlas"))];
const name = (f: string) => relative(src, f).replace(/\\/g, "/");
const holdsTheAddress = new Set(["atlas/AtlasScreen.tsx", "atlas/AtlasFrame.tsx"]);

describe("by construction: only the screen meets the router, and no view reads the selection off the address", () => {
  it("the guard reads the Atlas's sources and the Atlas kit's", () => {
    expect(files.map(name)).toEqual(
      expect.arrayContaining(["atlas/AtlasFrame.tsx", "atlas/AtlasScreen.tsx", "atlas/Overlays.tsx", "atlas/views/ProjectView.tsx", "atlas/views/mapView.tsx", "ui/atlas/Matrix.tsx", "ui/atlas/Breadcrumb.tsx"]),
    );
    expect(violations(readFileSync(join(src, "atlas", "AtlasScreen.tsx"), "utf8")).filter((v) => v.includes("router"))).toHaveLength(1);
    expect([aViewUrlHasNoSelectionKey, selectionIsTheResolversAnswer, aViewWritesAChange, aViewCannotWriteAWholeAddress]).toEqual([true, true, true, false]);
    expect([aWholeAddressIsNoBase, aMoveSelectsNothing, aPartialAddressIsNoMove, aBareRefIsNoTarget, theInspectorSelectsAnAnswer]).toEqual([false, false, false, false, true]);
  });

  it("no file of atlas/** or ui/atlas/** but AtlasScreen.tsx imports the router, touches history or location, or builds a link", () => {
    const found = files
      .filter((f) => name(f) !== "atlas/AtlasScreen.tsx")
      .flatMap((f) =>
        violations(readFileSync(f, "utf8"))
          .filter((v) => !(v.includes("selection key") && holdsTheAddress.has(name(f))))
          .map((v) => `${name(f)}: ${v}`),
      );
    expect(found).toEqual([]);
  });

  it("no file of atlas/** or ui/atlas/** imports from outside the pinned roots - and the kit and the two modules named from outside hold no router", () => {
    expect(files.flatMap((f) => strays(readFileSync(f, "utf8"), name(f)).map((root) => `${name(f)}: imports ${root}`))).toEqual([]);
    const kit = sources(join(src, "ui"));
    expect(kit.length).toBeGreaterThan(20);
    expect(
      kit.flatMap((f) =>
        violations(readFileSync(f, "utf8"))
          .filter((v) => !v.includes("selection key") && !v.includes("<a href>"))
          .map((v) => `${name(f)}: ${v}`),
      ),
    ).toEqual([]);
    for (const outside of ["shell/toasts.ts", "shell/toasts.tsx", "graph/AsOfBar.tsx"]) {
      let text: string;
      try {
        text = readFileSync(join(src, outside), "utf8");
      } catch {
        continue;
      }
      expect(
        violations(text).filter((v) => !v.includes("selection key")),
        outside,
      ).toEqual([]);
      expect(/\b(?:navigate|setAsOf|pushState|replaceState)\s*\(/.test(code(text)), outside).toBe(false);
    }
    expect(code(readFileSync(join(src, "graph", "AsOfBar.tsx"), "utf8"))).toMatch(/\bonPick\(/);
    expect(strays('import { jump } from "../../shell/jump";', "atlas/views/Bad.tsx")).toEqual(["shell/jump"]);
    expect(strays('export { jump } from "../graph/links";', "atlas/Bad.tsx")).toEqual(["graph/links"]);
    expect(strays('const m = await import("../../state");', "ui/atlas/Bad.tsx")).toEqual(["state"]);
    expect(strays('import { navigate } from "../routes";', "atlas/AtlasFrame.tsx")).toEqual(["routes"]);
    expect(
      strays('import { toast } from "../shell/toasts";\nimport { AsOfBar } from "../graph/AsOfBar";\nimport { t } from "@agentshub/core/i18n/t";\nimport { Chip } from "../ui/Chip";\nimport "./atlas.css";', "atlas/AtlasFrame.tsx"),
    ).toEqual([]);
    expect(strays('import { navigate } from "../routes";', "atlas/AtlasScreen.tsx")).toEqual([]);
  });

  it("no view and no file of the Atlas kit casts around its types, and no file of the Atlas casts a Target into being", () => {
    const viewsAndKit = files.filter((f) => name(f).startsWith("atlas/views/") || name(f).startsWith("ui/atlas/"));
    expect(viewsAndKit.length).toBeGreaterThan(10);
    expect(viewsAndKit.flatMap((f) => casts(readFileSync(f, "utf8")).map((v) => `${name(f)}: ${v}`))).toEqual([]);
    expect(files.flatMap((f) => casts(readFileSync(f, "utf8"), true).map((v) => `${name(f)}: ${v}`))).toEqual([]);
    expect(casts("const picked = (p.url as unknown as AtlasUrl).node;").join("; ")).toContain("as unknown as");
    expect(casts("const u = p.url as AtlasUrl;")).toEqual(["casts to the whole address (as AtlasUrl)"]);
    expect(casts("const u = p.url as Readonly<AtlasUrl>;")).toEqual(["casts to the whole address (as AtlasUrl)"]);
    expect(casts("const u = (p.url as any).node;")).toEqual(["casts to any"]);
    expect(casts('onSelect({ at: "here", node: ref, reveal: null } as Target);', true)).toEqual(["casts to a Target"]);
    for (const honest of ["const level = id as ZoomLevel;", "const first = hits[0] as AtlasHit;", "// never `as unknown as AtlasUrl`", 'import type { AtlasUrl } from "@agentshub/core/atlas/url";', 'const x = { kind: "heat" as const };'])
      expect(casts(honest), honest).toEqual([]);
  });

  it("self-test: the guard flags each of the three ways around it, and passes the honest forms", () => {
    const bad: [string, string][] = [
      ['import { navigate as jump } from "../../routes";\nexport const go = (to: string) => jump(to);', "imports the router"],
      ['export const go = (to: string) => window.history.pushState(null, "", to);', "history"],
      ["export function View(p: AtlasCanvasProps) {\n  const { step: rawStep, node: rawNode } = p.url;\n  return rawStep ?? rawNode;\n}", "selection key"],
    ];
    for (const [sample, what] of bad) expect(violations(sample).join("; "), sample).toContain(what);
    for (const sample of [
      'const r = await import("../routes");',
      'export { navigate } from "../routes";',
      "history.replaceState(null, '', to);",
      'globalThis["history"].back();',
      "window.location.assign(to);",
      "location.href = to;",
      'const origin = document["location"].origin;',
      '<a className="ah-link" href={to}>open</a>',
      "const picked = url.node ?? null;",
      "const { row } = url;",
    ])
      expect(violations(sample), sample).not.toEqual([]);
    for (const sample of [
      'import { writeAtlasUrl } from "@agentshub/core/atlas/write";',
      '<Icon name="history" />',
      "// navigate() is the screen's: see ../routes",
      "const { zoom, hide } = url;",
      "write(put(url, { node: ref }));",
      "const loc = useStore(location$);",
      'p.onUrl(changedView(p.url, "zoom", { zoom }));',
    ])
      expect(violations(sample), sample).toEqual([]);
  });
});

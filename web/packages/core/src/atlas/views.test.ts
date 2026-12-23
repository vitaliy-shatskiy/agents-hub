import { describe, expect, it } from "vitest";
import { cafeSet, cafeSets } from "./testing/cafe";
import { parseAtlasUrl } from "./url";
import { deployAttrs } from "./attrs";
import { rawNode, row, setOf } from "./testing/build";
import { atlasFace, atlasViewIds, atlasViewOf, atlasViews, findNode, probeOrigin, viewKinds, type AtlasViewId } from "./views";

const face = (kind: string, attrs: Record<string, unknown> = {}, view?: AtlasViewId) => atlasFace({ kind, unresolved: false, attrs }, view);
const c4 = (k: string) => k === "system" || k === "container" || k === "component";
const codeKinds = new Set(["cli-verb", "rpc", "method", "table"]);

describe("atlas views", () => {
  it("eight views in the README's order, each with its own jump key and icon", () => {
    expect(atlasViews.map((v) => v.id)).toEqual(["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"]);
    expect(atlasViews.map((v) => v.jump).join("")).toBe("LPDYMXCH");
    expect(new Set(atlasViews.map((v) => v.icon)).size).toBe(8);
    expect(atlasViews.map((v) => v.canvas)).toEqual(["bands", "bands", "sequence", "bands", "tables", "matrix", "bands", "bands"]);
    expect(["Landscape", "DataModel", "DATA_MODEL", "data-model", "Hooks"].map(atlasViewOf)).toEqual(["landscape", "data-model", "data-model", "data-model", "hooks"]);
    expect(atlasViewOf("Graph")).toBeNull();
  });

  it("atlasFace follows D190 - a C4 service services viz-1, a store table viz-5, generated files folder viz-8, an index branches viz-4; chips group, services, curly-brackets; scenario activity viz-8; deployment kinds as the table", () => {
    expect(face("container", { role: "process" })).toEqual({ icon: "services", family: 1, chipIcon: "services" });
    expect(face("container", { role: "store" })).toEqual({ icon: "table", family: 5, chipIcon: "services" });
    expect(face("container", { role: "files" })).toEqual({ icon: "folder", family: 8, chipIcon: "services" });
    expect(face("container", { role: "index" })).toEqual({ icon: "branches", family: 4, chipIcon: "services" });
    expect(face("container", { role: "endpoint" })).toEqual({ icon: "link", family: 6, chipIcon: "services" });
    expect(face("container", { role: "client" })).toEqual({ icon: "terminal", family: 6, chipIcon: "services" });
    expect(face("system", { c4: "store" })).toEqual({ icon: "table", family: 5, chipIcon: "group" });
    // a component by its c4.js kind: a store piece is a store, a class (interface, enum) a service
    expect(face("component", { kind: "store" })).toEqual({ icon: "table", family: 5, chipIcon: "curly-brackets" });
    expect(face("component", { kind: "class" })).toEqual({ icon: "services", family: 1, chipIcon: "curly-brackets" });
    // a word no deriver should write is drawn as a service and said, never silently
    expect(face("container", { role: "daemon" })).toEqual({ icon: "services", family: 1, chipIcon: "services", unknown: "daemon" });
    expect(face("component", { kind: "widget" })).toEqual({ icon: "services", family: 1, chipIcon: "curly-brackets", unknown: "widget" });
    expect(face("scenario")).toEqual({ icon: "activity", family: 8, chipIcon: "activity" });
    expect(face("service")).toEqual({ icon: "services", family: 1, chipIcon: "services" });
    expect(face("account")).toEqual({ icon: "user", family: 7, chipIcon: "user" });
    expect(face("endpoint")).toEqual({ icon: "link", family: 6, chipIcon: "link" });
    expect(face("registry-key")).toEqual({ icon: "parameters", family: 6, chipIcon: "parameters" });
    expect(face("directory")).toEqual({ icon: "folder", family: 8, chipIcon: "folder" });
    // other kinds use the graph vocabulary, with an Atlas icon where two kinds of one view would look alike
    expect(face("hook")).toEqual({ icon: "pipeline", family: 6, chipIcon: "pipeline" });
    expect(face("decision")).toEqual({ icon: "flag", family: 8, chipIcon: "flag" });
    expect(atlasFace({ kind: "service", unresolved: true, attrs: {} })).toEqual({ icon: "help", family: 5, chipIcon: "help" });
  });

  it("no two kinds drawn in one view share an icon (D190), but C4 kinds: the level says the kind, one C4 kind per level", () => {
    const clashes: string[] = [];
    for (const view of atlasViewIds) {
      const kinds = new Set([
        ...viewKinds[view],
        ...cafeSet(view)
          .nodes.filter((n) => !n.unresolved)
          .map((n) => n.kind),
      ]);
      const byIcon = new Map<string, Set<string>>();
      for (const k of kinds) {
        const icons = c4(k) ? ["process", "store", "files", "index", "endpoint", "client"].map((role) => face(k, { role, kind: role }, view).icon) : [face(k, {}, view).icon];
        for (const icon of icons) (byIcon.get(icon) ?? byIcon.set(icon, new Set()).get(icon)!).add(k);
      }
      // one canvas: the Code level draws no C4 node, so a store container and a table never sit side by side
      const canvases = (ks: Set<string>) => (view === "project" ? [[...ks].filter((k) => codeKinds.has(k)), [...ks].filter((k) => !codeKinds.has(k))] : [[...ks]]);
      for (const [icon, ks] of byIcon) for (const on of canvases(ks)) if (on.length > 1 && !on.every(c4)) clashes.push(`${view} ${icon}: ${on.sort().join(", ")}`);
    }
    expect(clashes).toEqual([]);
    expect(["claude-md", "model", "repo", "file"].map((k) => face(k, {}, "landscape").icon)).toEqual(["file", "lamp", "project", "article"]);
    expect(["table", "rpc", "cli-verb"].map((k) => face(k, {}, "project"))).toEqual([
      { icon: "table", family: 5, chipIcon: "table" },
      { icon: "link", family: 6, chipIcon: "link" },
      { icon: "terminal", family: 6, chipIcon: "terminal" },
    ]);
    for (const { view, set } of cafeSets()) {
      const byIcon = new Map<string, string>();
      for (const n of set.nodes.filter((x) => !x.unresolved)) {
        const icon = atlasFace(n, view).icon;
        // one canvas, as above: the project's Code level draws no C4 node, so an endpoint container and an RPC (both `link`) never meet
        const slot = view === "project" && codeKinds.has(n.kind) ? `code ${icon}` : icon;
        const other = byIcon.get(slot);
        if (other !== undefined && other !== n.kind) expect(c4(other) && c4(n.kind), `${view} ${icon}: ${other}, ${n.kind}`).toBe(true);
        byIcon.set(slot, n.kind);
      }
    }
  });

  it("findNode: table=facts names the table by its name", () => {
    const set = cafeSet("data-model");
    const url = parseAtlasUrl("/atlas/data-model", "?table=log_Change");
    expect(findNode(set, url.node as string)?.ref).toBe("table:{root}/repo@log_Change");
    expect(findNode(set, "table:{root}/repo@log_Change")?.kind).toBe("table");
    expect(findNode(set, "no such table")).toBeNull();
    // labels with a suffix: the name after "@" answers
    expect(findNode(set, "ord_Fts")?.ref).toBe("table:{root}/repo@ord_Fts");
    expect(findNode(set, "menu_Drink")?.ref).toBe("table:{root}/repo@menu_Drink");
    // table= looks at tables only: a file labelled like a table does not win
    const withFile = { nodes: [...set.nodes, { ...set.nodes.find((n) => n.kind === "file")!, ref: "file:x/ord_Fts", key: "x/ord_Fts", label: "ord_Fts" }] };
    expect(findNode(withFile, "ord_Fts")?.ref).toBe("file:x/ord_Fts");
    expect(findNode(withFile, "ord_Fts", "table")?.ref).toBe("table:{root}/repo@ord_Fts");
  });
  it("deployment: the probe's row wins over the install script's - a declared fact the machine shows otherwise merges to mismatch", () => {
    // the deploy script writes the declared half; the probe writes the observed half and the verdict
    const script = row("parser:deploy-script", { declared: { start: "automatic" }, installed: null, observed: null, state: "declared" }, "deploy/example-service.ps1");
    const probe = row(probeOrigin, { declared: { start: "automatic" }, installed: null, observed: { start: "manual" }, state: "mismatch" }, "probe:PC1");
    for (const attrs of [
      [script, probe],
      [probe, script],
    ]) {
      const set = setOf("deployment", [rawNode("service:AgentsHub", { attrs })]);
      const r = deployAttrs((set.nodes[0] as (typeof set.nodes)[number]).attrs);
      expect(r.ok && r.value.state).toBe("mismatch");
      expect(r.ok && r.value.observed).toEqual({ start: "manual" });
    }
    // the script alone stays declared
    const alone = setOf("deployment", [rawNode("service:AgentsHub", { attrs: [script] })]);
    const a = deployAttrs((alone.nodes[0] as (typeof alone.nodes)[number]).attrs);
    expect(a.ok && a.value.state).toBe("declared");
  });
});

import * as viewsOfAtlas from "./views";

describe("a module of the project's Component level", () => {
  it("is drawn with the folder icon in viz-3, as its frame; outside the project view it keeps the vocabulary's face", () => {
    const module = { kind: "module", unresolved: false, attrs: {} };
    expect(viewsOfAtlas.atlasFace(module, "project")).toMatchObject({ icon: "folder", family: 3 });
    expect(viewsOfAtlas.atlasFace(module, "landscape").icon).not.toBe("folder");
  });
});

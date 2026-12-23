import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { cafeFixturePath } from "@agentshub/core/atlas/testing/cafe";
import { rawEdge, rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import { decisionsSet, hooksSet, matrixSet, scenarioSet } from "@agentshub/core/atlas/testing/sets";
import { atlasViewOf, type RawAtlasSet } from "@agentshub/core/atlas/views";
import { cardCounts } from "@agentshub/core/atlas/units";
import { partsText } from "@agentshub/core/atlas/plural";
import { atlasFooter } from "@agentshub/core/atlas/footer";
import { renderSet, renderView } from "./render";
import { flowchart, mermaidNodes, seqText } from "./mermaid";
import { scalar, table } from "./toon";

const base = { scope: "all projects", limit: 50, command: "aghub atlas view {path}", generation: { id: "7", at: "2026-10-11T19:00:00Z" } };
const at = (view: string, search = "", path: string[] = []) => ({ ...base, path: ["/atlas", view, ...path.map(encodeURIComponent)].join("/"), search, command: `aghub atlas view ${view} {path}` });

const fixture = JSON.parse(readFileSync(cafeFixturePath, "utf8")) as { views: (RawAtlasSet & { view: string })[] };

describe("every view of the Cafe set renders through the site's derivation", () => {
  for (const raw of fixture.views) {
    const view = atlasViewOf(raw.view)!;
    it(view, () => {
      const out = renderView({ ...at(view), set: raw });
      expect(out.startsWith(`view: ${view}\nscope: all projects\ngeneration: "7 at 2026-10-11T19:00:00Z"\n`)).toBe(true);
      expect(out).toContain("```mermaid\n");
      // the View totals are the site's: cardCounts of the same set
      expect(out).toContain(
        partsText(atlasFooter(view, null, {}, null, { nodesCapped: false, edgesCapped: false, edgesTotal: 0 }, cardCounts(view, renderSetOf(view, raw))))
          .split(" · ")
          .at(-1)!,
      );
    });
  }
});

function renderSetOf(view: ReturnType<typeof atlasViewOf> & string, raw: RawAtlasSet) {
  return setOf(view, [...raw.nodes], [...raw.edges]);
}

describe("filters as the site's URL takes them", () => {
  it("hide unchecks a kind: counted, not drawn", () => {
    const set = decisionsSet();
    const all = renderSet(set, at("decisions"));
    const hidden = renderSet(set, at("decisions", "?hide=file"));
    expect(all).toMatch(/\n {2}file,4,true\n/);
    expect(hidden).toMatch(/\n {2}file,4,false\n/);
    expect(hidden).not.toContain("spec.md");
    expect(all).toContain("spec.md");
  });

  it("an unknown kind is said, never ignored", () => {
    const out = renderSet(decisionsSet(), at("decisions", "?hide=fiel"));
    expect(out).toContain("warning: --hide fiel: no such kind in the decisions view");
  });

  it("the view's own filters (hooks: effects, impl) and chips (decisions)", () => {
    expect(renderSet(hooksSet(), at("hooks"))).toMatch(/effects\[\d+\]\{kind,count,shown\}:/);
    expect(renderSet(decisionsSet(), at("decisions", "?only=uncited"))).toMatch(/chips\[2\]\{id,label,count,on\}:\n {2}uncited,[^\n]*,5,true/);
  });

  it("a table over the limit says how many it left out and the command that shows them", () => {
    const out = renderSet(decisionsSet(), { ...at("decisions"), limit: 2 });
    expect(out).toMatch(/more: \d+ not shown \(all: aghub atlas view decisions --limit \d+\)/);
  });

  it("a selected node: its rows and edges", () => {
    const out = renderSet(decisionsSet(), at("decisions", "?node=D2"));
    expect(out).toContain('selected: "decision:repo@D2"\n');
    expect(out).toContain('"{\\"summary\\":\\"D2 says.\\"');
    expect(renderSet(decisionsSet(), at("decisions", "?node=D99"))).toContain('selected: "not found: no node');
  });
});

describe("matrix and dynamic", () => {
  it("the matrix: cells with the cycle, its footer", () => {
    const out = renderSet(matrixSet(), at("matrix"));
    expect(out).toContain("mode: projects\n");
    expect(out).toMatch(/cells\[\d+\]\{row,col,kind,loop\}:/);
    expect(out).toContain("cycle");
    const packages = renderSet(matrixSet(), at("matrix", "", ["packages"]));
    expect(packages).toContain("mode: packages\n");
    expect(packages).toContain("conflict");
  });

  it("a scenario: 20 steps first, as the site opens it, and a sequence diagram", () => {
    const out = renderSet(scenarioSet(), at("dynamic", "", ["push"]));
    expect(out).toMatch(/steps\[20\]\{n,from,to,label,state,file,line\}:/);
    expect(out).toContain("more: 44 steps not shown (all: aghub atlas view dynamic push --steps 64)");
    expect(out).toContain("sequenceDiagram\n  participant a0 as CLI\n");
    expect(renderSet(scenarioSet(), at("dynamic", "?steps=64", ["push"]))).toMatch(/steps\[64\]/);
  });
});

describe("edge cases", () => {
  it("no generation and an empty set: said", () => {
    const out = renderView({ ...at("landscape"), generation: null, set: { nodes: [], edges: [], server: { nodesCapped: false, edgesCapped: false, edgesTotal: 0 } } });
    expect(out).toContain("generation: null\n");
    expect(out).toContain("note: no Atlas generation yet in this scope (aghub atlas push --config <file> --write, or aghub atlas refresh)");
    expect(out).toContain("note: the landscape view holds no node in scope all projects");
    expect(out).toContain("nodes[0]{");
  });

  it("over the diagram's cap: one pile per group", () => {
    const nodes = Array.from({ length: mermaidNodes + 5 }, (_, i) => rawNode(`skill:s${i}`));
    const edges = nodes.slice(1).map((n, i) => rawEdge(String(i), "skill:s0", "references", n.ref));
    const out = renderSet(setOf("landscape", nodes, edges), at("landscape"));
    expect(out).toMatch(/mermaid: \d+ piles \(one per group: 45 nodes/);
    expect(out).toMatch(/p0\["[^"]+ · 45"\]/);
  });

  it("the project view without a project names the keys there are", () => {
    const out = renderSet(setOf("project", [rawNode("container:core", { projectKeys: ["DM"] })]), at("project"));
    expect(out).toContain("projects[1]{key,nodes}:\n  DM,1\n");
    expect(out).toContain("note: name a project to draw it: aghub atlas view project DM");
  });
});

describe("toon and mermaid text", () => {
  it("quotes as the hub does", () => {
    expect([scalar("a b"), scalar("a,b"), scalar("12"), scalar("-x"), scalar(""), scalar(null), scalar(true)]).toEqual(["a b", '"a,b"', '"12"', '"-x"', '""', "null", "true"]);
    expect(table("t", ["a", "b"], [["x", 1]])).toBe("t[1]{a,b}:\n  x,1\n");
  });
  it("a label cannot end the box or the message", () => {
    const f = flowchart("LR", [], [{ id: "a", group: null, label: 'say "hi" <b>', planned: false }], []);
    expect(f.text).toContain('n0["say #quot;hi#quot; #lt;b#gt;"]');
    expect(seqText("a; b #1")).toBe("a#59; b #35;1");
  });
});

import { describe, expect, it } from "vitest";
import { defaultAtlasUrl, formatAtlasUrl, parseAtlasUrl, signedItem, signedWord, type AtlasUrl } from "./url";
import { atlasViewIds, type AtlasViewId } from "./views";

const parse = (href: string) => {
  const i = href.indexOf("?");
  return i < 0 ? parseAtlasUrl(href, "") : parseAtlasUrl(href.slice(0, i), href.slice(i));
};
const roundTrip = (href: string) => formatAtlasUrl(parse(href));

describe("parseAtlasUrl / formatAtlasUrl", () => {
  it("every documented example parses (table= on the data model and hook= on the hooks view, node= elsewhere; formatted back in the canonical form)", () => {
    const examples: [string, string][] = [
      ["/atlas/deployment?node=service:AgentsHub&only=mismatch", "/atlas/deployment?node=service:AgentsHub&only=mismatch"],
      ["/atlas/data-model/memory?table=facts", "/atlas/data-model/memory?table=facts"],
      ["/atlas/matrix/packages?row=solution-project:Core&col=package:Grpc", "/atlas/matrix/packages?row=solution-project:Core&col=package:Grpc"],
      ["/atlas/decisions?zoom=middle&only=uncited", "/atlas/decisions?zoom=middle&only=uncited"],
      ["/atlas/hooks?effects=-context,-observe&hook=hook:PreToolUse:git-guard", "/atlas/hooks?hook=hook:PreToolUse:git-guard&effects=-context,-observe"],
      ["/atlas/landscape?zoom=far&node=skill:wrap&hide=reads", "/atlas/landscape?node=skill:wrap&hide=reads"],
      [
        "/atlas/project/agents-hub/component/core-service/tasks?node=component:TaskService&overlay=commits&asof=2026-10-09T12:00:00Z&diff=1",
        "/atlas/project/agents-hub/component/core-service/tasks?node=component:TaskService&overlay=commits&asof=2026-10-09T12:00:00Z&diff=1",
      ],
    ];
    for (const [href, canonical] of examples) expect(roundTrip(href), href).toBe(canonical);
    expect(parse("/atlas/data-model/memory?table=facts")).toMatchObject({ view: "data-model", path: ["memory"], node: "facts" });
    expect(parse("/atlas/hooks?effects=-context,-observe&hook=h")).toMatchObject({ node: "h", effects: ["-context", "-observe"] });
    // node= wins over the others; every key reads in every view, and is written back as its view names it
    expect(parse("/atlas/hooks?hook=a&node=b").node).toBe("b");
    expect(roundTrip("/atlas/data-model?node=table:x")).toBe("/atlas/data-model?table=table:x");
    expect(roundTrip("/atlas/hooks?node=hook:x")).toBe("/atlas/hooks?hook=hook:x");
    expect(roundTrip("/atlas/landscape?hook=hook:x")).toBe("/atlas/landscape?node=hook:x");
  });

  it("the project path /atlas/project/<project key>/<level>/<container>/<module>/<component> round-trips at every depth", () => {
    const paths = [
      ["agents-hub"],
      ["agents-hub", "context"],
      ["agents-hub", "container"],
      ["agents-hub", "component", "core-service"],
      ["agents-hub", "component", "core-service", "tasks"],
      ["agents-hub", "code", "core-service", "tasks", "Task Service/v2"],
    ];
    for (const path of paths) {
      const u: AtlasUrl = { ...defaultAtlasUrl("project"), path };
      const href = formatAtlasUrl(u);
      expect(parse(href), href).toEqual(u);
    }
    expect(formatAtlasUrl({ ...defaultAtlasUrl("project"), path: ["agents-hub", "code", "core-service", "tasks", "Task Service/v2"] })).toBe("/atlas/project/agents-hub/code/core-service/tasks/Task%20Service%2Fv2");
    // a level that is none, a path deeper than its level: no path
    expect(parse("/atlas/project/agents-hub/levels").path).toEqual([]);
    expect(parse("/atlas/project/a/code/b/c/d/e").path).toEqual([]);
    expect(parse("/atlas/project/a/context/x").path).toEqual([]);
    expect(parse("/atlas/project/a/container/x").path).toEqual([]);
    expect(parse("/atlas/project/a/component/c/m/x").path).toEqual([]);
  });

  it("zoom far|middle|near only; mid and anything else is the view's default", () => {
    expect(parse("/atlas/landscape?zoom=mid").zoom).toBe("far");
    expect(parse("/atlas/landscape?zoom=near").zoom).toBe("near");
    expect(parse("/atlas/hooks?zoom=far").zoom).toBe("far");
    expect(parse("/atlas/hooks?zoom=Far").zoom).toBe("near");
    expect(roundTrip("/atlas/landscape?zoom=mid")).toBe("/atlas/landscape");
    expect(roundTrip("/atlas/hooks?zoom=far")).toBe("/atlas/hooks?zoom=far");
  });

  it("round trip for every field and every view", () => {
    const pathOf: Record<AtlasViewId, string[]> = {
      landscape: [],
      project: ["agents-hub", "code", "core", "tasks", "TaskService"],
      dynamic: ["push"],
      deployment: [],
      "data-model": ["memory"],
      matrix: ["packages"],
      decisions: [],
      hooks: [],
    };
    for (const view of atlasViewIds) {
      const u: AtlasUrl = {
        view,
        path: pathOf[view],
        node: "file:C:/x/a b,c?.md",
        zoom: view === "landscape" ? "middle" : "far",
        hide: ["agent", "file"],
        hideEdges: ["names", "runs"],
        hideStates: ["amended", "in-code"],
        only: "mismatch",
        overlay: "tasks",
        asOf: "2026-10-09T12:00:00.250+03:00",
        diff: true,
        effects: ["-context", "deny"],
        impl: ["host"],
        row: "solution-project:A&B",
        col: "package:C#",
        step: 30,
        steps: 40,
        q: "spec + 50%",
        project: "agents-hub",
        org: "personal",
      };
      const href = formatAtlasUrl(u);
      expect(parse(href), href).toEqual(u);
    }
    expect(parse(formatAtlasUrl(defaultAtlasUrl()))).toEqual(defaultAtlasUrl());
    expect(formatAtlasUrl(defaultAtlasUrl())).toBe("/atlas");
    expect(formatAtlasUrl({ ...defaultAtlasUrl(), q: "spec" })).toBe("/atlas?q=spec");
  });

  it("garbage -> defaults", () => {
    expect(parse("/atlas/nope/x?node=a")).toEqual({ ...defaultAtlasUrl(), node: "a" });
    expect(parse("/elsewhere?q=a")).toEqual({ ...defaultAtlasUrl(), q: "a" });
    const g = parse("/atlas/landscape?zoom=x&step=-1&overlay=heat&asof=yesterday&diff=yes&hide=%E0%A4%A&effects=,&impl=,,&only=&node=");
    expect(g).toEqual(defaultAtlasUrl("landscape"));
    // a list item is any word: none of these is malformed
    expect(parse("/atlas/landscape?hide=A%20B&effects=-&impl=host,")).toMatchObject({ hide: ["A B"], effects: ["-"], impl: ["host"] });
    expect(parse("/atlas/dynamic/push?step=1.5").step).toBeNull();
    expect(parse("/atlas/dynamic/push?step=0").step).toBeNull();
    expect(parse("/atlas/landscape?asof=2026-02-30T00:00:00Z").asOf).toBeNull();
    expect(parse("/atlas/landscape?diff=1").diff).toBe(false); // diff only with an instant
    expect(parse("/atlas/project/%E0%A4%A").path).toEqual([]);
    expect(parse("/atlas/matrix/rows").path).toEqual([]);
    expect(parse("/atlas/landscape/extra").path).toEqual([]);
    expect(parse("/atlas/dynamic/a/b").path).toEqual([]);
  });

  it("keys in a fixed order, lists sorted and once each", () => {
    const shuffled = "/atlas/landscape?org=o&project=p&q=s&diff=1&asof=2026-10-09T12:00:00Z&overlay=commits&step=2&col=c&row=r&impl=script&effects=deny&only=x&hideEdges=runs&hide=skill,agent,skill&node=n&zoom=near";
    expect(roundTrip(shuffled)).toBe("/atlas/landscape?zoom=near&node=n&hide=agent,skill&hideEdges=runs&only=x&effects=deny&impl=script&row=r&col=c&step=2&overlay=commits&asof=2026-10-09T12:00:00Z&diff=1&q=s&project=p&org=o");
    // a repeated list key reads like a comma list
    expect(parse("/atlas/landscape?hide=b&hide=a").hide).toEqual(["a", "b"]);
  });
});

describe("a list key holds any word of the server's", () => {
  it("an item is percent-encoded on its own and the list is split on the literal comma: a word with a capital, an underscore, a space or a comma round-trips", () => {
    const u = { ...defaultAtlasUrl("hooks"), effects: ["-add_context", "-Block"], hide: ["Test Project", "a,b"], impl: ["-C# host"] };
    const href = formatAtlasUrl(u);
    expect(href).toBe("/atlas/hooks?hide=Test%20Project,a%2Cb&effects=-Block,-add_context&impl=-C%23%20host");
    expect(parse(href)).toEqual({ ...u, effects: ["-Block", "-add_context"] });
    expect(formatAtlasUrl(parse(href))).toBe(href);
    // a repeated key and a comma list read alike; an empty item is none; an item that cannot be decoded drops its key
    expect(parse("/atlas/hooks?hide=a,,b&hide=c+d").hide).toEqual(["a", "b", "c d"]);
    expect(parse("/atlas/hooks?hide=a,%E0%A4%A").hide).toEqual([]);
    expect(formatAtlasUrl({ ...defaultAtlasUrl("hooks"), hide: [""], hideEdges: ["x", ""] })).toBe("/atlas/hooks?hideEdges=x");
  });
});

describe("the decisions state filter", () => {
  it("hideStates= lists the hidden states as hide= lists hidden kinds: sorted, after hideEdges, empty = every state shown; a state is any word", () => {
    expect(defaultAtlasUrl("decisions").hideStates).toEqual([]);
    expect(parse("/atlas/decisions?hideStates=superseded,in-code").hideStates).toEqual(["in-code", "superseded"]);
    expect(parse("/atlas/decisions?hideStates=in-code&hideStates=amended").hideStates).toEqual(["amended", "in-code"]);
    expect(roundTrip("/atlas/decisions?hideStates=superseded,in-code&zoom=middle&only=uncited")).toBe("/atlas/decisions?zoom=middle&hideStates=in-code,superseded&only=uncited");
    expect(roundTrip("/atlas/decisions?only=uncited&hideStates=amended&hide=file")).toBe("/atlas/decisions?hide=file&hideStates=amended&only=uncited");
    expect(parse("/atlas/decisions?hideStates=in-code,Bad State").hideStates).toEqual(["Bad State", "in-code"]);
    expect(parse("/atlas/decisions?hideStates=in-code,%").hideStates).toEqual([]);
    expect(parse("/atlas/decisions?state=in-code").hideStates).toEqual([]);
    expect(formatAtlasUrl(defaultAtlasUrl("decisions"))).toBe("/atlas/decisions");
  });

  it("steps= (the dynamic view's open steps, the frame's key) round-trips before step=; a malformed value is none", () => {
    const u = parseAtlasUrl("/atlas/dynamic/push", "?step=30&steps=40");
    expect([u.steps, u.step]).toEqual([40, 30]);
    expect(formatAtlasUrl(u)).toBe("/atlas/dynamic/push?steps=40&step=30");
    expect(parseAtlasUrl("/atlas/dynamic/push", "").steps).toBeNull();
    expect(formatAtlasUrl({ ...defaultAtlasUrl("dynamic"), path: ["push"] })).toBe("/atlas/dynamic/push");
    for (const bad of ["0", "-20", "1.5", "all", ""]) expect(parseAtlasUrl("/atlas/dynamic/push", `?steps=${bad}`).steps, bad).toBeNull();
    const again = parseAtlasUrl("/atlas/dynamic/push", "?steps=60");
    expect(parseAtlasUrl("/atlas/dynamic/push", `?${formatAtlasUrl(again).split("?")[1]}`)).toEqual(again);
  });

  it('Dash: a word that itself starts with "-" keeps its dash percent-encoded, so "-x hides x" stays unambiguous', () => {
    const u = { ...defaultAtlasUrl("hooks"), hide: ["-x"], effects: [signedItem("-x", false), signedItem("-x", true), signedItem("x", true), signedItem("%2Dy", false)] };
    const href = formatAtlasUrl(u);
    // the only bare dash at the start of an item is the sign
    expect(href).toBe("/atlas/hooks?hide=%2Dx&effects=%252Dy,%2Dx,-%2Dx,-x");
    const back = parseAtlasUrl(href.split("?")[0] as string, `?${href.split("?")[1]}`);
    expect(back.hide).toEqual(["-x"]);
    expect(back.effects.map(signedWord)).toEqual([
      { hidden: false, word: "%2Dy" },
      { hidden: false, word: "-x" },
      { hidden: true, word: "-x" },
      { hidden: true, word: "x" },
    ]);
    expect(formatAtlasUrl(back)).toBe(href);
    // what a hand writes: "--x" is "hide -x", read into the one form
    expect(parseAtlasUrl("/atlas/hooks", "?effects=--x&impl=-host").effects).toEqual([signedItem("-x", true)]);
    expect(parseAtlasUrl("/atlas/hooks", "?effects=--x&impl=-host").impl).toEqual(["-host"]);
    expect(signedWord("-host")).toEqual({ hidden: true, word: "host" });
    expect(signedItem("host", true)).toBe("-host");
  });
});

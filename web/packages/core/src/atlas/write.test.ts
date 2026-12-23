import { describe, expect, it, vi } from "vitest";
import { defaultAtlasUrl, parseAtlasUrl, projectPath, type AtlasUrl } from "./url";
import { atlasHref, canWrite, writeAtlasUrl } from "./write";

const project = (path: string[], o: Partial<AtlasUrl> = {}): AtlasUrl => ({ ...defaultAtlasUrl("project"), path, ...o });
const current = project(["agents-hub", "container"]);

describe("writeAtlasUrl: the one writer", () => {
  it("a state a reload reads back is written as it is", () => {
    const next = project(["agents-hub", "component", "src/hub", "A.B"], { node: "component:A.B.C", zoom: "far" });
    expect(writeAtlasUrl(current, next)).toEqual({ url: next, href: "/atlas/project/agents-hub/component/src%2Fhub/A.B?zoom=far&node=component:A.B.C", refused: false });
    expect(canWrite(next)).toBe(true);
  });

  it("a state that would not read back is refused: it throws under a test runner, and in production the address stays and the refusal is logged", () => {
    const lost: [string, AtlasUrl][] = [
      ["an empty project key", project(["", "container"])],
      ["an empty container", project(["agents-hub", "component", "", "Tasks"])],
      ["a dot segment", project(["..", "container"])],
      ["a single dot", { ...defaultAtlasUrl("dynamic"), path: ["."] }],
      ["a level that is none", project(["agents-hub", "levels"])],
      ["a path deeper than its level", project(["agents-hub", "container", "hub"])],
      ["a path on the home", { ...defaultAtlasUrl(), path: ["agents-hub"] }],
      ["a path on a view that takes none", { ...defaultAtlasUrl("landscape"), path: ["x"] }],
      ["a matrix mode that is none", { ...defaultAtlasUrl("matrix"), path: ["rows"] }],
      ["a step that is none", { ...defaultAtlasUrl("dynamic"), path: ["push"], step: 0 }],
      ["an instant that is none", { ...defaultAtlasUrl("landscape"), asOf: "yesterday" }],
      ["half a surrogate pair", { ...defaultAtlasUrl("landscape"), node: "file:a\uD800" }],
    ];
    const log = vi.spyOn(console, "error").mockImplementation(() => undefined);
    for (const [name, next] of lost) {
      expect(atlasHref(next), name).toBeNull();
      expect(canWrite(next), name).toBe(false);
      expect(() => writeAtlasUrl(current, next), name).toThrow(/a write refused/);
      expect(writeAtlasUrl(current, next, false), name).toEqual({ url: current, href: "/atlas/project/agents-hub/container", refused: true });
    }
    expect(log).toHaveBeenCalledTimes(lost.length);
    log.mockRestore();
    expect(canWrite(null)).toBe(false);
    // a filter word is never refused, whatever the server calls it
    for (const word of ["Test Project", "add_context", "Block", "a,b", "-", "100%", "é"])
      for (const key of ["hide", "hideEdges", "hideStates", "effects", "impl"] as const) {
        const next = { ...defaultAtlasUrl("hooks"), [key]: [word, `-${word}`] };
        expect(canWrite(next), `${key} ${word}`).toBe(true);
        expect(writeAtlasUrl(current, next), `${key} ${word}`).toMatchObject({ refused: false });
      }
  });

  it("an empty or dot path segment is impossible, not encoded: the address reads as no path, so the writer never writes one", () => {
    for (const href of ["/atlas/project//container", "/atlas/project/a/component//m", "/atlas/project/./container", "/atlas/project/a/code/c/../x", "/atlas/dynamic/..", "/atlas/data-model/"])
      expect(parseAtlasUrl(href, "").path, href).toEqual([]);
  });

  it("projectPath builds a project's path part by part, or nothing", () => {
    expect(projectPath("k", "context", "c", "m", "x")).toEqual(["k", "context"]);
    expect(projectPath("k", "container", "c")).toEqual(["k", "container"]);
    expect(projectPath("k", "component")).toEqual(["k", "component"]);
    expect(projectPath("k", "component", "c", "m", "x")).toEqual(["k", "component", "c", "m"]);
    expect(projectPath("k", "code", "c/d", "m", "x y")).toEqual(["k", "code", "c/d", "m", "x y"]);
    expect(projectPath("k", "code", "c")).toEqual(["k", "code", "c"]);
    // no key, a part without the one before it, a part no address carries: no path
    for (const none of [
      projectPath(undefined, "container"),
      projectPath(null, "context"),
      projectPath("", "container"),
      projectPath("k", "component", null, "m"),
      projectPath("k", "code", "c", undefined, "x"),
      projectPath("k", "component", ""),
      projectPath("..", "context"),
    ])
      expect(none).toBeNull();
    // every path it builds is one the writer takes
    for (const path of [projectPath("a b", "code", "c/d", "m%", "x?#")]) expect(canWrite(project(path as string[]))).toBe(true);
  });
});

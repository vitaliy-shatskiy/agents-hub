import { describe, expect, it } from "vitest";
import { layoutBands } from "../layout/bands";
import { diffSets } from "./diff";
import { deriveLandscape } from "./landscape";
import { commitHeat, containerTasks, generationSteps, markTally, nodeCommits, overlayOn, overlaysOffered, type TaskOverlay } from "./overlays";
import { rawEdge, rawNode, row, setOf } from "./testing/build";
import { defaultAtlasUrl } from "./url";
import { overlayOrigin } from "./views";

const url = (path: string[], o: Partial<ReturnType<typeof defaultAtlasUrl>> = {}) => ({ ...defaultAtlasUrl("project"), path, ...o });

describe("atlas overlays", () => {
  it("heat steps at 0, 3, 9, 19, 20", () => {
    expect([0, 1, 3, 4, 9, 10, 19, 20, 500].map(commitHeat)).toEqual([1, 2, 2, 3, 3, 4, 4, 5, 5]);
  });

  it("Commits is offered at Component level only, Tasks at Container level only, nothing outside a project", () => {
    expect(overlaysOffered(url(["hub", "component", "core"]))).toEqual(["commits"]);
    expect(overlaysOffered(url(["hub", "container"]))).toEqual(["tasks"]);
    expect(overlaysOffered(url(["hub", "context"]))).toEqual([]);
    expect(overlaysOffered(url(["hub", "code", "core", "m", "c"]))).toEqual([]);
    expect(overlaysOffered(url(["hub"]))).toEqual([]);
    expect(overlaysOffered({ ...defaultAtlasUrl("landscape") })).toEqual([]);
  });

  it("an overlay of another level is not drawn; Tasks is not drawn in an as-of view", () => {
    expect(overlayOn(url(["hub", "component", "core"], { overlay: "commits" }))).toBe("commits");
    expect(overlayOn(url(["hub", "container"], { overlay: "commits" }))).toBeNull();
    expect(overlayOn(url(["hub", "container"], { overlay: "tasks" }))).toBe("tasks");
    expect(overlayOn(url(["hub", "container"], { overlay: "tasks", asOf: "2026-10-01T10:00:00Z" }))).toBeNull();
    expect(overlayOn(url(["hub", "component", "core"], { overlay: "commits", asOf: "2026-10-01T10:00:00Z" }))).toBe("commits");
  });

  it("a node's commits are counted at the instant asked: now, or the as-of instant", () => {
    const days = ["2026-09-01", "2026-09-20", "2026-10-05"];
    const set = setOf("project", [rawNode("component:A", { attrs: [row(overlayOrigin, { lastCommitAt: "2026-10-05T09:00:00Z", commitDays: days })] }), rawNode("component:B")]);
    const [a, b] = set.nodes;
    expect(nodeCommits(a!, "2026-10-06T12:00:00Z")).toEqual({ commits: 2, daysAgo: 1, heat: 2 });
    // as of 21.09 the commit of 05.10 is not there yet
    expect(nodeCommits(a!, "2026-09-21T00:00:00Z")).toEqual({ commits: 2, daysAgo: 1, heat: 2 });
    expect(nodeCommits(a!, "2026-09-10T00:00:00Z")).toEqual({ commits: 1, daysAgo: 9, heat: 2 });
    expect(nodeCommits(b!, "2026-10-06T12:00:00Z")).toBeNull();
  });

  it("the Tasks total counts a task in two containers once; a container the answer does not name has 0 tasks", () => {
    const o: TaskOverlay = {
      readAt: "2026-10-06T10:12:44Z",
      total: 3,
      containers: [
        {
          container: "hub",
          counts: [
            { status: "open", count: 2 },
            { status: "blocked", count: 0 },
          ],
        },
        { container: "cli", counts: [{ status: "open", count: 2 }] },
      ],
    };
    expect(containerTasks(o, "hub")).toEqual({ total: 2, counts: [{ status: "open", count: 2 }] });
    expect(containerTasks(o, "db")).toEqual({ total: 0, counts: [] });
    expect(containerTasks(null, "hub")).toEqual({ total: 0, counts: [] });
    // the containers sum to 4, the hub's total says 3: one task touches both
    expect(o.containers.reduce((s, c) => s + containerTasks(o, c.container).total, 0)).toBe(4);
  });

  it("marked = drawn + held, for nodes and for edges, at every level", () => {
    const skills = (n: number) => Array.from({ length: n }, (_, i) => rawNode(`skill:s${i}`));
    const file = rawNode("file:C:/f.md");
    const then = setOf("landscape", [...skills(6), file], [rawEdge("e0", "skill:s0", "references", file.ref)]);
    const now = setOf("landscape", [...skills(12), file], [rawEdge("e0", "skill:s0", "references", file.ref), rawEdge("e1", "skill:s1", "references", file.ref)]);
    const diff = diffSets(then, now);
    expect(diff.nodes.added).toBe(6);
    for (const zoom of ["far", "middle", "near"] as const) {
      const canvas = deriveLandscape(now, { ...defaultAtlasUrl("landscape"), zoom }, { viewport: { width: 1920, height: 1080 }, diff });
      const tally = markTally(diff, layoutBands(canvas.input as Parameters<typeof layoutBands>[0]));
      expect(tally.nodes.marked, zoom).toBe(diff.nodeMarks.size);
      expect(tally.nodes.drawn + tally.nodes.held, zoom).toBe(tally.nodes.marked);
      expect(tally.edges.marked, zoom).toBe(diff.edgeMarks.size);
      expect(tally.edges.drawn + tally.edges.held, zoom).toBe(tally.edges.marked);
      if (zoom === "near") expect(tally.nodes.held, zoom).toBe(0);
      if (zoom === "far") expect(tally.nodes.held, zoom).toBeGreaterThan(0);
    }
  });

  it("the arrows step between generations: from now to the one before the newest, past the last one to now", () => {
    const ats = ["2026-10-06T10:00:00Z", "2026-10-05T10:00:00Z", "2026-10-04T10:00:00Z"];
    expect(generationSteps(ats, null)).toEqual({ before: ["2026-10-05T10:00:00Z", "2026-10-04T10:00:00Z"], after: [] });
    expect(generationSteps(ats, "2026-10-05T10:00:00Z")).toEqual({ before: ["2026-10-04T10:00:00Z"], after: [] });
    expect(generationSteps(ats, "2026-10-04T10:00:00Z")).toEqual({ before: [], after: ["2026-10-05T10:00:00Z"] });
    expect(generationSteps(ats, "2026-10-04T18:00:00+02:00")).toEqual({ before: ["2026-10-04T10:00:00Z"], after: ["2026-10-05T10:00:00Z"] });
    // an instant that is no instant, a generation listed twice
    expect(generationSteps([...ats, ats[0]!, "nope"], null).before).toHaveLength(2);
  });
});

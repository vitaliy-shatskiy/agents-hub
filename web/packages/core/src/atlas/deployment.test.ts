import { describe, expect, it } from "vitest";
import { layoutBands, type BandLayoutInput } from "../layout/bands";
import { bandId } from "./canvas";
import { deriveDeployment } from "./deployment";
import { atlasFooter } from "./footer";
import { partsText } from "./plural";
import { deploymentSet } from "./testing/sets";
import { defaultAtlasUrl } from "./url";

const ctx = { viewport: { width: 1920, height: 1080 }, diff: null };

describe("deriveDeployment", () => {
  it("a chip keeps the count it would leave; the footer counts what is drawn", () => {
    const set = deploymentSet();
    const all = deriveDeployment(set, defaultAtlasUrl("deployment"), ctx);
    expect(all.chips.map((c) => [c.id, c.count, c.on])).toEqual([
      ["mismatch", 1, false],
      ["observed-only", 1, false],
      ["declared-only", 1, false],
    ]);
    const l = layoutBands(all.input as BandLayoutInput);
    const footer = atlasFooter("deployment", l.counts, all.extra, null, set.server, []);
    expect(partsText(footer)).toBe("5 nodes in 4 groups · 4 edges · 1 mismatch · 1 observed, not declared · 1 declared, not observed");
    const only = deriveDeployment(set, { ...defaultAtlasUrl("deployment"), only: "mismatch" }, ctx);
    expect(only.chips.map((c) => [c.id, c.count, c.on])).toEqual([
      ["mismatch", 1, true],
      ["observed-only", 1, false],
      ["declared-only", 1, false],
    ]);
    const lo = layoutBands(only.input as BandLayoutInput);
    expect(partsText(atlasFooter("deployment", lo.counts, only.extra, null, set.server, []))).toBe("1 node in 1 group · 0 edges · 1 mismatch · 0 observed, not declared · 0 declared, not observed");
  });

  it("declared-not-observed is planned; observed-only tagged; access lines quiet with the badges on the node", () => {
    const c = deriveDeployment(deploymentSet(), defaultAtlasUrl("deployment"), ctx);
    const input = c.input as BandLayoutInput;
    expect(input.axis).toBe("columns");
    const node = (ref: string) => input.nodes.find((n) => n.id === bandId(ref));
    expect(node("directory:C:/ProgramData/AgentsHub")?.planned).toBe(true);
    expect(node("service:AgentsHub")?.planned).toBeUndefined();
    expect(c.notes.get(bandId("account:NT SERVICE\\AgentsHub"))?.tag?.key).toBe("atlas.deploy.observedOnly");
    expect(c.notes.get(bandId("directory:C:/ProgramData/AgentsHub/logs"))?.access).toEqual({ hub: "R", owner: "F" });
    expect(
      input.edges
        .filter((e) => e.quiet)
        .map((e) => e.id)
        .sort(),
    ).toEqual(["2", "3"]);
    // left: service and account; right: endpoints and directories
    expect(input.groups.map((g) => [g.id, g.band])).toEqual([
      ["kind:service", 0],
      ["kind:account", 0],
      ["kind:endpoint", 1],
      ["kind:directory", 1],
    ]);
    expect(layoutBands(input).counts.edges.held.quiet).toBe(2);
  });
});

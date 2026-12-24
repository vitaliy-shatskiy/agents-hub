// @vitest-environment jsdom
// `eachAlone` reopens later pages at a prepared address only when `prepare` itself wrote one.
import { afterEach, beforeAll, describe, expect, it } from "vitest";
import { eachAlone, resetPage, warmUp, type Mounted } from "./atlasSweep";

beforeAll(() => warmUp(["landscape"]));
afterEach(resetPage);

describe("eachAlone", () => {
  it("keeps every page on the start's own address when the page writes on mount and prepare writes nothing", () => {
    // A stale key: the frame drops it on mount, a write no prepare click made.
    const start = "/atlas/landscape?node=skill:nope";
    const mountWrites: string[][] = [];
    const prepare = (m: Mounted) => void mountWrites.push(m.hrefs());
    const fired = eachAlone(start, "[data-node='skill:s7'], [data-node='skill:s8'], [data-node='skill:s9']", {}, prepare);
    expect(fired).toBe(3);
    expect(mountWrites.length).toBe(3);
    for (const w of mountWrites) expect(w).toEqual(["/atlas/landscape"]);
  });
});

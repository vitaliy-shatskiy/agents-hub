import { expect, test } from "./coverage/fixture";
import { aghub, seedProject, seedSlice, seedTasks } from "./aghub";

// A project seeded after seedSlice: the import keys rows by `backlog:<n>` across projects, so numbering must not
// collide.
test("seedTasks seeds a second project after seedSlice: its rows numbered after every imported row, DM untouched", ({}, info) => {
  const cs = seedSlice();
  // a project per viewport: the second run seeds after the first one's rows as well
  const key = info.project.name.startsWith("2560") ? "SA" : "SB";
  const cwd = seedProject(key, `Seed after slice ${key}`);
  const ids = seedTasks(cwd, key, [{ title: "Second seed open" }, { title: "Second seed done", status: "done" }, { title: "Second seed dropped", status: "dropped" }]);

  const numbers = ids.map((id) => Number(id.slice(`${key}-`.length)));
  expect(ids.every((id) => id.startsWith(`${key}-`))).toBe(true);
  expect(numbers[0]).toBeGreaterThan(250);
  expect(numbers).toEqual([numbers[0], numbers[0]! + 1, numbers[0]! + 2]);

  const listed = aghub(["list", "--status", "all", "--json"], { cwd });
  expect(listed.code, listed.stdout + listed.stderr).toBe(0);
  const tasks = (listed.json as { tasks?: { displayId: string; title: string; status: string }[] } | undefined)?.tasks ?? [];
  expect(tasks.map((t) => [t.displayId, t.title, t.status])).toEqual([
    [ids[0], "Second seed open", "open"],
    [ids[1], "Second seed done", "done"],
    [ids[2], "Second seed dropped", "dropped"],
  ]);
  // other specs share the hub and add DM tasks while this one runs, so DM is checked by content, not by a count
  const inCs = aghub(["list", "--status", "all", "--json", "--grep", "Second seed"], { cwd: cs });
  expect(inCs.code, inCs.stdout + inCs.stderr).toBe(0);
  expect((inCs.json as { tasks?: unknown[] } | undefined)?.tasks ?? []).toEqual([]);
});

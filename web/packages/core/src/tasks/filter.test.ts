import { describe, expect, it } from "vitest";
import { activeFields, barFields, changedByOf, clearField, defaultFilter, fieldActive, isTaskIdText, parseTasksUrl, presetOf, sinceOf, savedViewFilter, savedViewOrder, tasksUrl, toFilterInput, type TasksUrl } from "./filter";
import { liveStatuses } from "./vocab";

describe("defaultFilter", () => {
  it("the default filter: the toolbar's project, else all; the live statuses", () => {
    expect(defaultFilter("DM")).toMatchObject({ projects: ["DM"], org: "all", statuses: [...liveStatuses], text: "" });
    expect(defaultFilter(null).projects).toBeNull();
  });
  it("the URL defaults: list, no grouping, updated newest first", () => expect(parseTasksUrl("")).toEqual({ filter: defaultFilter(null), view: "list", group: "none", order: "updated", saved: null, selected: null }));
});

describe("tasks URL", () => {
  it("round-trips every field", () => {
    const u = { ...parseTasksUrl(""), view: "board" as const, order: "priority" as const, filter: { ...defaultFilter("DM"), labels: ["by-agent"], text: "a b" } };
    expect(parseTasksUrl(tasksUrl(u))).toEqual(u);
  });

  it("round-trips a URL with every field set", () => {
    const u: TasksUrl = {
      filter: {
        projects: ["DM", "AG"],
        org: "work",
        statuses: ["blocked", "open"],
        types: ["bug", "story"],
        priorities: ["P0", "P1"],
        sizes: ["XS", "L"],
        labels: ["needs-owner", "a&b=c"],
        readyOnly: true,
        blockedOnly: true,
        changedSince: "2026-10-08T12:00:00.000Z",
        changedBy: "agent",
        session: "site:0123456789abcdef",
        text: "50%_x ?#&",
      },
      view: "board",
      group: "project",
      order: "number",
      saved: "by-agent",
      selected: "DEMO-12",
    };
    expect(parseTasksUrl(tasksUrl(u))).toEqual(u);
  });

  it("all statuses round-trip as null", () => {
    const u = { ...parseTasksUrl(""), filter: { ...defaultFilter(null), statuses: null } };
    expect(tasksUrl(u)).toBe("?status=all");
    expect(parseTasksUrl(tasksUrl(u))).toEqual(u);
  });

  it("only what differs from the defaults, in a stable key order", () => {
    expect(tasksUrl(parseTasksUrl(""))).toBe("");
    const u = { ...parseTasksUrl(""), selected: "DM-1", order: "number" as const, filter: { ...defaultFilter("DM"), text: "x" } };
    expect(tasksUrl(u)).toBe("?project=DM&q=x&sort=number&task=DM-1");
  });

  it("since takes a calendar date or an instant with its offset only", () => {
    for (const bad of ["1", "2026", "Oct 8 2026", "2026-13-01", "2026-10-08 12:00", "2026-02-30", "2026-02-30T00:00Z", "2026-10-08T12:00", "2026-10-08T24:00Z", "2026-10-08T12:00+25:00"])
      expect(parseTasksUrl(`?since=${encodeURIComponent(bad)}`).filter.changedSince).toBeNull();
    for (const good of ["2026-10-08", "2024-02-29", "2026-10-08T12:00Z", "2026-10-08T12:00:00.000Z", "2026-10-08T12:00:00+03:00"]) expect(parseTasksUrl(`?since=${encodeURIComponent(good)}`).filter.changedSince).toBe(good);
  });

  it("a since date reaches the server as its local midnight, an instant as written", () => {
    const local = new Date(2026, 9, 8).toISOString();
    expect(toFilterInput({ ...defaultFilter(null), changedSince: "2026-10-08" }).changedSince).toBe(local);
    expect(toFilterInput({ ...defaultFilter(null), changedSince: "2026-10-08T12:00:00+03:00" }).changedSince).toBe("2026-10-08T12:00:00+03:00");
  });

  it("reads the palette's link", () => expect(parseTasksUrl("?project=DM").filter).toEqual(defaultFilter("DM")));

  it("garbage falls back to defaults", () => expect(parseTasksUrl("?status=nope&sort=x&view=y").filter).toEqual(defaultFilter(null)));

  it("each malformed value falls back on its own, never throws", () => {
    const u = parseTasksUrl("?status=open&status=nope&priority=P9&size=XL&org=mars&ready=yes&since=not-a-date&by=robot&group=epic&saved=x&view=grid&sort=&task=&q=ok&%E0%A4%A=1");
    expect(u).toEqual({ ...parseTasksUrl(""), filter: { ...defaultFilter(null), text: "ok" } });
  });
});

describe("toFilterInput: an id text", () => {
  it("drops the status filter for DM-n in any case and a bare number, keeps it for words", () => {
    for (const text of ["DEMO-1328", " demo-1328 ", "1328"]) {
      expect(isTaskIdText(text), text).toBe(true);
      expect(toFilterInput({ ...defaultFilter("DM"), text }).statuses, text).toBeNull();
    }
    for (const text of ["probe B7", "DM-", "1328 x", ""]) expect(isTaskIdText(text), text).toBe(false);
    expect(toFilterInput({ ...defaultFilter("DM"), text: "probe 1328" }).statuses).not.toBeNull();
  });
});

describe("toFilterInput", () => {
  it("TaskFilterInput variables, enums upper case, empty lists as null", () => {
    const f = { ...defaultFilter(null), statuses: ["in_progress", "blocked"] as const, priorities: ["P1"] as const, sizes: ["M"] as const, org: "personal" as const, changedBy: "owner" as const };
    expect(toFilterInput({ ...f, statuses: [...f.statuses], priorities: [...f.priorities], sizes: [...f.sizes] })).toEqual({
      projects: null,
      org: "PERSONAL",
      statuses: ["IN_PROGRESS", "BLOCKED"],
      types: null,
      priorities: ["P1"],
      sizes: ["M"],
      labels: null,
      readyOnly: false,
      blockedOnly: false,
      changedSince: null,
      changedBy: "OWNER",
      changedBySession: null,
      text: null,
    });
  });
  it("all statuses and a text", () => {
    const v = toFilterInput({ ...defaultFilter("DM"), statuses: null, text: "a", session: "site:1", changedBy: "agent" });
    expect(v).toMatchObject({ projects: ["DM"], statuses: null, text: "a", changedBySession: "site:1", changedBy: "AGENT" });
  });
});

describe("savedViewFilter", () => {
  const now = new Date("2026-10-09T18:00:00.000Z");
  const base = { ...defaultFilter("DM"), org: "work" as const, text: "dropped by a view", labels: ["x"] };
  const scope = { ...defaultFilter(null), projects: ["DM"], org: "work" as const };

  it("keeps the scope, drops the rest of the filter", () => {
    expect(savedViewFilter("ready", base, now)).toEqual({ ...scope, statuses: null, readyOnly: true });
  });
  it("the six views of TaskListQueries.SavedViews", () => {
    expect(savedViewFilter("waiting", base, now)).toEqual({ ...scope, labels: ["needs-owner"] });
    expect(savedViewFilter("in-progress", base, now)).toEqual({ ...scope, statuses: ["in_progress"] });
    expect(savedViewFilter("blocked", base, now)).toEqual({ ...scope, statuses: ["blocked"] });
    expect(savedViewFilter("by-agent", base, now)).toEqual({ ...scope, labels: ["by-agent"] });
    expect(savedViewFilter("recent", base, now)).toEqual({ ...scope, statuses: null, changedSince: "2026-10-08T18:00:00.000Z" });
  });
  it("by-agent lists newest first; the others keep the list's order", () => {
    expect(savedViewOrder["by-agent"]).toBe("newest");
    expect(savedViewOrder.waiting).toBeNull();
  });
});

describe("bar fields", () => {
  it("the fields in the bar's order; Due / defer waits for a server condition", () => expect(barFields).toEqual(["status", "priority", "type", "labels", "by", "size", "since", "text"]));
  it("the default filter has no field with a value; the live statuses are Status's default", () => {
    expect(activeFields(defaultFilter("DM"))).toEqual([]);
    expect(activeFields({ ...defaultFilter(null), statuses: null, labels: ["x"], text: "cache", changedBy: "owner" })).toEqual(["status", "labels", "by", "text"]);
  });
  it("clearing a field brings it back to its default", () => {
    const f = { ...defaultFilter(null), statuses: null, sizes: ["S" as const], changedSince: "2026-10-01" };
    for (const x of barFields) expect(fieldActive({ ...f, ...clearField(x) }, x)).toBe(false);
  });
  it("Changed by as a set: one author is that author, both or none no condition", () => {
    expect(changedByOf(["owner"])).toBe("owner");
    expect(changedByOf(["agent"])).toBe("agent");
    expect(changedByOf(["owner", "agent"])).toBeNull();
    expect(changedByOf([])).toBeNull();
  });
  it("Changed since presets are local calendar dates, and a date reads back as its preset", () => {
    const now = new Date(2026, 9, 11, 22, 30);
    expect(sinceOf("today", now)).toBe("2026-10-11");
    expect(sinceOf("3d", now)).toBe("2026-10-08");
    expect(sinceOf("7d", now)).toBe("2026-10-04");
    expect(presetOf("2026-10-08", now)).toBe("3d");
    expect(presetOf("2026-10-01", now)).toBeNull();
    expect(presetOf(null, now)).toBeNull();
  });
});

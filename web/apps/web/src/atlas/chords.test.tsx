// @vitest-environment jsdom
import { cleanup, fireEvent, render } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { dataModelSet, projectSet } from "@agentshub/core/atlas/testing/sets";
import { rawNode, setOf } from "@agentshub/core/atlas/testing/build";
import { defaultAtlasUrl } from "@agentshub/core/atlas/url";
import { EntityTable } from "../ui/atlas/EntityTable";
import { Matrix } from "../ui/atlas/Matrix";
import { SequenceDiagram } from "../ui/atlas/SequenceDiagram";
import { ViewCard } from "../ui/atlas/ViewCard";
import { AtlasFrame } from "./AtlasFrame";
import { AtlasHome } from "./AtlasHome";
import { DataModelView } from "./views/DataModelView";
import { LandscapeView } from "./views/LandscapeView";
import { ProjectView } from "./views/ProjectView";
import { mountView } from "./views/mountView";

vi.mock("../ui/diagram/measure", () => ({ createPlateMeasurer: () => Promise.resolve(() => 0) }));

interface Handler {
  name: string;
  keys: string[];
  mount: () => { on: HTMLElement | Window; acted: () => boolean };
}

const hit = { ref: "skill:a", kind: "skill", key: "a", label: "a", work: false };
const handlers: Handler[] = [
  {
    name: "Matrix: the arrow keys move the selection",
    keys: ["ArrowRight", "ArrowDown"],
    mount() {
      const act = vi.fn();
      const r = render(<Matrix label="m" rows={["a", "b"]} cols={["x", "y"]} onCellClick={act} />);
      return { on: r.container.querySelector<HTMLElement>("[data-cell='0,0']")!, acted: () => act.mock.calls.length > 0 };
    },
  },
  {
    name: "SequenceDiagram: Enter and Space select a step",
    keys: ["Enter", " "],
    mount() {
      const act = vi.fn();
      const r = render(
        <SequenceDiagram
          actors={[
            { id: "a", label: "A" },
            { id: "b", label: "B" },
          ]}
          messages={[{ id: "1", from: "a", to: "b", label: "call" }]}
          onSelect={act}
        />,
      );
      return { on: r.container.querySelector<HTMLElement>("[data-step='1']")!, acted: () => act.mock.calls.length > 0 };
    },
  },
  {
    name: "EntityTable: Enter and Space act on the table",
    keys: ["Enter", " "],
    mount() {
      const act = vi.fn();
      const r = render(<EntityTable id="t" name="t" columns={[]} more={0} box={{ x: 0, y: 0, w: 120, h: 40 }} selected={false} dimmed={false} tooltip="t" onClick={act} />);
      return { on: r.container.querySelector<HTMLElement>("[data-entity='t']")!, acted: () => act.mock.calls.length > 0 };
    },
  },
  {
    name: "ViewCard: Enter opens the view",
    keys: ["Enter"],
    mount() {
      const act = vi.fn();
      const r = render(<ViewCard id="landscape" title="Landscape" icon="project" question="?" counts="1" generated={null} selected={false} active={false} onSelect={() => undefined} onOpen={act} />);
      return { on: r.container.querySelector<HTMLElement>("button")!, acted: () => act.mock.calls.length > 0 };
    },
  },
  {
    name: "the home's search: Enter opens the first hit, Escape clears",
    keys: ["Enter", "Escape"],
    mount() {
      const act = vi.fn();
      const r = render(
        <AtlasHome home={null} loading={false} selected={null} onSelect={() => undefined} onOpen={() => undefined} q="a" results={[{ view: "landscape", total: 1, hits: [hit] }]} searchError={null} onQuery={act} onHit={act} />,
      );
      return { on: r.container.querySelector<HTMLElement>("input")!, acted: () => act.mock.calls.length > 0 };
    },
  },
  {
    name: "the project view: a level key and Backspace",
    keys: ["1", "Backspace"],
    mount() {
      const v = mountView(ProjectView, "/atlas/project/agents-hub/container", projectSet());
      return { on: v.stage(), acted: () => v.calls.length > 0 };
    },
  },
  {
    name: "the data model: Backspace leaves a module",
    keys: ["Backspace"],
    mount() {
      const v = mountView(DataModelView, "/atlas/data-model/Tasks", dataModelSet());
      return { on: v.stage(), acted: () => v.calls.length > 0 };
    },
  },
  {
    name: "a map: F fits",
    keys: ["f", "F"],
    mount() {
      const v = mountView(
        LandscapeView,
        "/atlas/landscape?zoom=near",
        setOf(
          "landscape",
          Array.from({ length: 400 }, (_, i) => rawNode(`skill:s${i}`)),
        ),
      );
      return { on: v.stage(), acted: () => v.calls.length > 0 };
    },
  },
  {
    name: "the frame: search, up, zoom",
    keys: ["/", "Backspace", "+", "G"],
    mount() {
      const act = vi.fn();
      render(<AtlasFrame url={defaultAtlasUrl("landscape")} home={null} set={null} then={null} loading={false} error={null} measure={null} viewport={{ width: 1200, height: 800 }} onUrl={act} onRefresh={() => undefined} regenerated={0} />);
      return {
        on: window,
        acted: () => {
          fireEvent.keyDown(window, { key: "L" });
          return act.mock.calls.length > 0;
        },
      };
    },
  },
];

afterEach(cleanup);

describe("a key with Ctrl, Alt or Meta is the browser's, in every key handler of the Atlas and of its kit parts", () => {
  for (const h of handlers)
    for (const key of h.keys) {
      it(`${h.name} - ${JSON.stringify(key)} alone acts`, () => {
        const m = h.mount();
        fireEvent.keyDown(m.on, { key });
        expect(m.acted()).toBe(true);
      });
      for (const mod of ["ctrlKey", "altKey", "metaKey"] as const)
        it(`${h.name} - ${JSON.stringify(key)} with ${mod} is left alone: nothing acts, the default stays`, () => {
          const m = h.mount();
          expect(fireEvent.keyDown(m.on, { key, [mod]: true })).toBe(true);
          expect(m.acted()).toBe(false);
        });
    }
});

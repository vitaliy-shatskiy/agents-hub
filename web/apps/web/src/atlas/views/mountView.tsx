import { render } from "@testing-library/react";
import { useMemo, useState, type ComponentType, type ReactNode } from "react";
import type { AtlasFooterPart } from "@agentshub/core/atlas/footer";
import { applyWrite, knownDrawn, layoutStamp, resolveSelection, type AtlasDrawn } from "@agentshub/core/atlas/selection";
import { viewUrl, type AtlasUrl } from "@agentshub/core/atlas/url";
import { readAtlasHref, writeAtlasUrl } from "@agentshub/core/atlas/write";
import type { AtlasSet } from "@agentshub/core/atlas/views";
import type { AtlasCanvasProps, AtlasFilters } from "../types";

export const plate = (text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0);

/** A view under test with the frame's side of the contract: the whole address in state, writes applied through the
 * one writer. */
export function mountView(View: ComponentType<AtlasCanvasProps>, start: string, set: AtlasSet | ((u: AtlasUrl) => AtlasSet)) {
  const calls: { url: string; push: boolean }[] = [];
  const seen: { footer: readonly AtlasFooterPart[] | null; filters: AtlasFilters | null } = { footer: null, filters: null };
  function Harness() {
    const [url, setUrl] = useState(() => readAtlasHref(start));
    const [toolbar, setToolbar] = useState<ReactNode>(null);
    const [inspector, setInspector] = useState<ReactNode>(null);
    const [said, setSaid] = useState<{ at: string; drawn: AtlasDrawn } | null>(null);
    // One set while the address stands: a new one on every render would lay out and report without end.
    const now = useMemo(() => (typeof set === "function" ? set(url) : set), [url]);
    const stamp = layoutStamp(url);
    const forView = useMemo(() => viewUrl(url), [stamp]);
    const drawn = said?.drawn ?? null;
    const selection = resolveSelection(
      url,
      knownDrawn(
        drawn,
        (ref) => now.nodes.some((n) => n.ref === ref),
        () => "no",
      ),
      drawn,
    );
    return (
      <>
        <div data-test-toolbar="">{toolbar}</div>
        <div data-test-inspector="">{inspector}</div>
        <View
          url={forView}
          selection={selection}
          set={now}
          then={null}
          measure={plate}
          viewport={{ width: 1920, height: 1080 }}
          onUrl={(asked, push = false) => {
            const w = writeAtlasUrl(url, applyWrite(url, asked));
            calls.push({ url: w.href, push });
            setUrl(w.url);
          }}
          onFooter={(parts) => {
            seen.footer = parts;
          }}
          onToolbar={setToolbar}
          onFilters={(f) => {
            seen.filters = f;
          }}
          onInspector={setInspector}
          onDrawn={(d) => setSaid(d === null ? null : { at: stamp, drawn: d })}
        />
      </>
    );
  }
  const r = render(<Harness />);
  const stage = () => r.container.querySelector("[data-atlas-stage]") as HTMLElement;
  return { ...r, calls, seen, stage, last: () => calls[calls.length - 1]?.url ?? null };
}

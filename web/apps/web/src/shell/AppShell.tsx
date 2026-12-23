import { createContext, useContext, type ReactNode } from "react";
import { TooltipLayer } from "../ui/Tooltip";

/** False while the hub does not answer: editors turn read-only. */
export const EditsContext = createContext(true);
export const useEditsOn = () => useContext(EditsContext);

export function AppShell({
  toolbar,
  banner,
  stripe,
  statusBar,
  left,
  main,
  right,
  bottom,
  editsOn,
  children,
}: {
  toolbar: ReactNode;
  banner?: ReactNode;
  stripe: ReactNode;
  statusBar: ReactNode;
  left?: ReactNode;
  main: ReactNode;
  right?: ReactNode;
  bottom?: ReactNode;
  editsOn: boolean;
  children?: ReactNode;
}) {
  return (
    <EditsContext value={editsOn}>
      <div className="ah-shell" data-edits={editsOn ? "on" : "off"}>
        {toolbar}
        {banner && <div className="ah-winbar">{banner}</div>}
        <div className="flex min-h-0 flex-1">
          {stripe}
          <div className="flex min-w-0 flex-1 flex-col gap-island pr-island">
            <div className="flex min-h-0 flex-1 gap-island">
              {left}
              {main}
              {right}
            </div>
            {bottom}
          </div>
        </div>
        {statusBar}
        {children}
        <TooltipLayer />
      </div>
    </EditsContext>
  );
}

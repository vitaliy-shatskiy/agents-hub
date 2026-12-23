import type { ReactNode } from "react";
import type { Place } from "../routes";

export interface ScreenSlots {
  left?: ReactNode;
  main: ReactNode;
  right?: ReactNode;
}

/** The component identity must be stable (a module-level function): it holds state shared by its slots. */
export interface ScreenProps {
  place: Place;
  children: (slots: ScreenSlots) => ReactNode;
}

import { useMemo } from "react";
import { usePaletteFacts } from "../facts/paletteFacts";
import { usePaletteNodes } from "../graph/paletteNodes";
import { usePaletteTasks } from "../tasks/paletteTasks";
import type { PaletteGroup } from "./CommandPalette";

/** What the hub finds for the typed text, in this order: tasks, facts, graph nodes. */
export function usePaletteFound(text: string): PaletteGroup[] {
  const tasks = usePaletteTasks(text);
  const facts = usePaletteFacts(text, tasks.settled);
  const nodes = usePaletteNodes(text, tasks.settled && facts.settled, facts.listed);
  return useMemo(() => [tasks, facts, nodes], [tasks, facts, nodes]);
}

import { store } from "../state";
import type { PaletteGroup } from "./CommandPalette";

export type PaletteSource = PaletteGroup | ((query: string) => PaletteGroup);

const sources = store<readonly PaletteSource[]>([]);

export const paletteSources = sources;

export const registeredGroups = (list: readonly PaletteSource[], query: string): PaletteGroup[] => list.map((g) => (typeof g === "function" ? g(query) : g));

/** Lets a screen add entries without editing `Shell.tsx`; call the returned function on unmount. */
export function registerPaletteGroup(group: PaletteSource): () => void {
  // Each registration is held once, even for the same group twice.
  const own: PaletteSource = typeof group === "function" ? (q) => group(q) : { ...group };
  sources.set([...sources.get(), own]);
  return () => sources.set(sources.get().filter((g) => g !== own));
}

/** By its physical key, so a Cyrillic layout opens the palette too. */
export const opensPalette = (e: Pick<KeyboardEvent, "ctrlKey" | "metaKey" | "altKey" | "code">): boolean => (e.ctrlKey || e.metaKey) && !e.altKey && e.code === "KeyK";

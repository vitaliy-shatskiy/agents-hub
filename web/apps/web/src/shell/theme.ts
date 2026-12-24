// System, Light or Dark in localStorage `agents-hub.theme` (D114); System is not stored. public/theme.js applies a
// choice before the first paint (the CSP allows no inline script).

export type ThemeChoice = "system" | "light" | "dark";

const key = "agents-hub.theme";

export function storedTheme(): ThemeChoice {
  try {
    const v = localStorage.getItem(key);
    return v === "light" || v === "dark" ? v : "system";
  } catch {
    return "system"; // storage blocked
  }
}

export function resolveTheme(choice: ThemeChoice): "light" | "dark" {
  if (choice !== "system") return choice;
  return window.matchMedia("(prefers-color-scheme: light)").matches ? "light" : "dark";
}

/** With System there is no `data-theme` and the CSS follows the OS. */
export function applyTheme(choice: ThemeChoice) {
  const root = document.documentElement;
  if (choice === "system") root.removeAttribute("data-theme");
  else root.setAttribute("data-theme", choice);
  root.setAttribute("data-theme-choice", choice);
}

export function setTheme(choice: ThemeChoice) {
  try {
    if (choice === "system") localStorage.removeItem(key);
    else localStorage.setItem(key, choice);
  } catch {
    // Storage blocked: the choice holds for this page only.
  }
  applyTheme(choice);
}

export function watchTheme(onChange: (choice: ThemeChoice) => void): () => void {
  const onStorage = (e: StorageEvent) => {
    if (e.key !== key && e.key !== null) return;
    const choice = storedTheme();
    applyTheme(choice);
    onChange(choice);
  };
  window.addEventListener("storage", onStorage);
  return () => window.removeEventListener("storage", onStorage);
}

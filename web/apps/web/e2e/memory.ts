// Helpers over the seeded memory: they compare what the site shows with the CLI and the bytes on disk.
import { expect, type Page } from "@playwright/test";
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { aghub } from "./aghub";
import { readState } from "./hub";

/** The memory roots: personal (project DM), work (project WK) and org (no project, flipped by the seed). */
export function memoryDirs(root: string = readState().root) {
  const base = join(root, "memory");
  return { personal: join(base, "personal"), work: join(base, "work"), org: join(base, "org") };
}

/** `Memory:Roots:*` of the test hub, in config order: personal first. */
export function memoryRootArgs(root: string): string[] {
  const d = memoryDirs(root);
  return [
    `--Memory:Roots:0:Path=${d.personal}`,
    "--Memory:Roots:0:Org=Personal",
    "--Memory:Roots:0:ProjectKey=DM",
    `--Memory:Roots:0:RepoPath=${join(root, "repo-DM")}`,
    `--Memory:Roots:1:Path=${d.work}`,
    "--Memory:Roots:1:Org=Acme",
    "--Memory:Roots:1:ProjectKey=WK",
    `--Memory:Roots:1:RepoPath=${join(root, "repo-WK")}`,
    `--Memory:Roots:2:Path=${d.org}`,
    "--Memory:Roots:2:Org=Acme",
  ];
}

export function factCount(project: string, stale = false): number {
  const r = aghub(["fact", "list", "--project", project, ...(stale ? ["--stale"] : []), "--json", "--limit", "200"]);
  const reply = r.json as { facts?: unknown[]; remaining?: number } | undefined;
  if (r.code !== 0 || !reply) throw new Error(`aghub fact list --project ${project} exited ${r.code}:\n${r.stdout}${r.stderr}`);
  return (reply.facts?.length ?? 0) + (reply.remaining ?? 0);
}

/** proto JSON omits defaults, so a fresh fact has no `isStale` */
export interface ShownFact {
  displayId: string;
  isStale?: boolean;
  /** Unix milliseconds (int64, as a string in proto JSON) or an instant. */
  verifiedAt?: string | number;
  [field: string]: unknown;
}

export function factShow(id: string, org?: string): ShownFact {
  const r = aghub(["fact", "show", id, ...(org ? ["--org", org] : []), "--json"]);
  const fact = (r.json as { fact?: ShownFact } | undefined)?.fact;
  if (r.code !== 0 || !fact) throw new Error(`aghub fact show ${id} exited ${r.code}:\n${r.stdout}${r.stderr}`);
  return fact;
}

export function verifiedMs(f: ShownFact): number | null {
  const v = f.verifiedAt;
  if (v === undefined || v === null || v === "" || v === "0" || v === 0) return null;
  const n = Number(v);
  return Number.isFinite(n) ? n : Date.parse(String(v));
}

/** `aghub memory flipped --dir <dir>`: 3 when the directory is flipped, 0 when not; anything else throws. */
export function flippedExit(dir: string): 0 | 3 {
  const r = aghub(["memory", "flipped", "--dir", dir]);
  if (r.code !== 0 && r.code !== 3) throw new Error(`aghub memory flipped --dir ${dir} exited ${r.code}:\n${r.stdout}${r.stderr}`);
  return r.code;
}

/** every flipped directory, as a human user sees it */
export function flippedDirs(): string[] {
  const r = aghub(["memory", "flipped", "--json"]);
  const reply = r.json as { directories?: { state?: string; directory?: string }[] } | undefined;
  if ((r.code !== 0 && r.code !== 3) || !reply) throw new Error(`aghub memory flipped --json exited ${r.code}:\n${r.stdout}${r.stderr}`);
  const flipped = (reply.directories ?? []).filter((d) => d.state === "flipped").map((d) => d.directory ?? "");
  if ((r.code === 3) !== flipped.length > 0) throw new Error(`aghub memory flipped --json exited ${r.code} and lists ${flipped.length} flipped:\n${r.stdout}`);
  return flipped;
}

export function diskHash(path: string): string {
  return createHash("sha256").update(readFileSync(path)).digest("hex");
}

/** Opens a memory card of the tree in its File view (a click selects the card, a second opens its tab) and waits for the strip. */
export async function openCardFile(page: Page, name: RegExp) {
  const item = page.getByRole("tree", { name: "Memory cards" }).getByRole("treeitem", { name }).first();
  await item.click();
  await expect(item).toHaveAttribute("aria-selected", "true");
  await item.click();
  await showFileView(page);
}

export async function showFileView(page: Page) {
  const file = page.getByRole("radiogroup", { name: "Card view" }).getByRole("radio", { name: /^File/ });
  await expect(file).toBeVisible();
  if ((await file.getAttribute("aria-checked")) !== "true") await file.click();
  await expect(page.getByRole("region", { name: "Card file" })).toBeVisible();
}

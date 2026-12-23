import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { diskHash, memoryDirs, openCardFile, showFileView } from "./memory";
import { expectNoPageScroll, expectNoProblems, shotThemes, signedIn, url } from "./support";

// The File view's hash equals the file's, for fixtures whose bytes are hard to keep (BOM, CRLF, no final newline).
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const strip = () => page.getByRole("region", { name: "Card file" });

const files = [
  { file: "bom.md", card: /with-bom|^bom\b/ },
  { file: "plain-crlf.md", card: /printer-queue|plain-crlf/ },
  { file: "no-final-newline.md", card: /no-final-newline/ },
];

test("file view hash = disk hash", async () => {
  for (const f of files) {
    await page.goto(url("/facts?project=DM"));
    await openCardFile(page, f.card);
    await expect(strip()).toContainText(`SHA-256 ${diskHash(join(memoryDirs().personal, f.file))}`);
    await expect(strip()).toContainText("file matches");
    await expectNoPageScroll(page);
  }
  await expect(strip()).toContainText("no final newline");
  await shotThemes(page, test.info(), "memcard-file-view");
});

/** Reads the open card's file again; true when the strip shows the hash of the bytes on disk now and `state`. */
async function reread(path: string, state: "file matches" | "file differs"): Promise<boolean> {
  await page.reload();
  await showFileView(page);
  const text = (await strip().textContent()) ?? "";
  return text.includes(`SHA-256 ${diskHash(path)}`) && text.includes(state);
}

// The hub's watcher turns a hand edit into a fact about 2 s later and the file matches again, so a read after that
// proves nothing: the edit is retried with another line.
test("a hand edit says file differs", async () => {
  test.setTimeout(240_000);
  const path = join(memoryDirs().personal, "plain-crlf.md");
  const original = readFileSync(path);
  const line = original.toString("utf8").split("\r\n").length;
  const notice = page.getByText(new RegExp(`differs from what the hub generates from its facts: line ${line}\\b`));
  const followed = () => expect.poll(() => reread(path, "file matches"), { timeout: 40_000, intervals: [500] }).toBe(true);
  let attempts = 0;
  let seen = false;
  try {
    await page.goto(url("/facts?project=DM"));
    await openCardFile(page, files[1]!.card);
    while (!seen && attempts < 5) {
      attempts++;
      await followed();
      writeFileSync(path, Buffer.concat([original, Buffer.from(`A line added by hand, attempt ${attempts}.\r\n`, "utf8")]));
      seen = (await reread(path, "file differs")) && (await notice.isVisible());
      if (!seen) writeFileSync(path, original);
    }
    test.info().annotations.push({ type: "hand-edit", description: `seen at attempt ${attempts}` });
    expect(seen, `"file differs" with line ${line} was not shown in ${attempts} hand edits`).toBe(true);
    await expectNoPageScroll(page);
    await shotThemes(page, test.info(), "memcard-differs");
  } finally {
    writeFileSync(path, original);
  }
  await followed();
});

import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { addTask, seedSlice } from "./aghub";
import { expectNoProblems, signedIn, url } from "./support";

// The card's History toolbar stays whole and clickable at every width; at 1280 px and below the Inspector and Activity
// overlay the card.
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let id = "";

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  id = addTask(seedSlice(), `History toolbar ${info.project.name}`);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

for (const size of [
  { width: 1920, height: 1080 },
  { width: 1280, height: 800 },
  { width: 820, height: 1000 },
]) {
  test(`the History toolbar takes clicks at ${size.width} px`, async ({}, info) => {
    test.skip(info.project.name !== "1920x1080", "walks its own window sizes");
    await page.setViewportSize(size);
    await page.goto(url(`/tasks/${id}`));
    await page.getByRole("tab", { name: "History", exact: true }).click();
    const status = page.getByRole("button", { name: "Status", exact: true });
    await status.click();
    await expect(status).toHaveAttribute("aria-pressed", "true");
    const author = page.getByRole("radiogroup", { name: "Author" });
    const owner = author.getByRole("radio", { name: "owner" });
    const agents = author.getByRole("radio", { name: "Agents" });
    await owner.click();
    await expect(owner).toHaveAttribute("aria-checked", "true");
    await agents.click();
    await expect(agents).toHaveAttribute("aria-checked", "true");
    await expect(owner).toHaveAttribute("aria-checked", "false");
  });
}

test("at 1280 px the stripe opens the Inspector over the card, its button and Esc close it", async ({}, info) => {
  test.skip(info.project.name !== "1920x1080", "walks its own window size");
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto(url(`/tasks/${id}`));
  await page.getByRole("tab", { name: "History", exact: true }).click();
  const toggle = page.getByRole("navigation", { name: "Right tool windows" }).getByRole("button", { name: "Inspector", exact: true });
  const inspector = page.getByRole("region", { name: "Inspector", exact: true });
  const author = page.getByRole("radiogroup", { name: "Author" });
  await expect(inspector).toBeHidden();

  await toggle.click();
  await expect(toggle).toHaveAttribute("aria-pressed", "true");
  for (const text of ["Project", "Size, hours", "Labels", "Provenance"]) await expect(inspector.getByText(text, { exact: true })).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(inspector).toBeHidden();
  await expect(author).toBeVisible();

  await toggle.click();
  await expect(inspector).toBeVisible();
  await inspector.getByRole("button", { name: "Close the Inspector and Activity" }).click();
  await expect(inspector).toBeHidden();
  await expect(toggle).toHaveAttribute("aria-pressed", "false");

  for (const name of ["owner", "Agents", "Everyone"]) {
    const radio = author.getByRole("radio", { name });
    await radio.click();
    await expect(radio).toHaveAttribute("aria-checked", "true");
  }
});

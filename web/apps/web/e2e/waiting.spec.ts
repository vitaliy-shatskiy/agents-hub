import { expect, test, type BrowserContext, type Page } from "./coverage/fixture";
import { addTask, cliCount, seedSlice, showTask } from "./aghub";
import { expectNoProblems, seedWaiting, shot, shotThemes, signedIn, url } from "./support";

test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let cs = "";

test.beforeAll(async ({ browser }, info) => {
  ({ context, page } = await signedIn(browser, info));
  cs = seedSlice();
  await seedWaiting(page);
});
test.afterEach(() => expectNoProblems());
test.afterAll(async () => {
  await context?.close();
  expectNoProblems();
});

const island = () => page.getByRole("region", { name: "Waiting for you", exact: true });
// the toolbar has no counter: the island's header is the count

async function expectCounts(n: number) {
  await expect(island().locator("header")).toHaveText(new RegExp(`^Waiting for you\\s*${n}\\b`));
}

test("waiting count and answer", async ({}, info) => {
  await page.goto(url("/tasks?project=DM"));
  const seeded = cliCount(cs, "decision");
  expect(seeded).toBe(5);
  await expectCounts(seeded);

  const title = `probe ${info.project.name}`;
  const id = addTask(cs, title, { labels: ["needs-owner"] });
  expect(cliCount(cs, "decision")).toBe(seeded + 1);
  await expectCounts(seeded + 1);

  const card = island().getByRole("article", { name: `${id}, ${title}` });
  await card.getByRole("button", { name: "Answer" }).click();
  const dialog = page.getByRole("dialog", { name: `Answer ${id}` });
  await dialog.getByLabel("Your answer").fill("Decided in the acceptance run");
  // one row, Cancel first, the primary last, equal widths, inside the window
  const row = await dialog.evaluate((d) => {
    const modal = d.closest(".ah-dialog")!;
    const buttons = [...modal.querySelectorAll<HTMLElement>(".ah-dialog__footer button")];
    return {
      labels: buttons.map((b) => b.querySelector(".ah-btn__label")?.textContent ?? ""),
      tips: buttons.map((b) => b.title),
      widths: buttons.map((b) => Math.round(b.getBoundingClientRect().width)),
      tops: buttons.map((b) => Math.round(b.getBoundingClientRect().top)),
      spill: buttons
        .filter((b) => {
          const cs = getComputedStyle(b);
          const label = b.querySelector(".ah-btn__label")!;
          const room = b.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
          return label.getBoundingClientRect().width > room + 0.5 || label.getClientRects().length > 1;
        })
        .map((b) => b.textContent),
      right: modal.getBoundingClientRect().right,
      // a row wider than the modal is cut at its left edge
      outside: buttons.filter((b) => b.getBoundingClientRect().left < modal.getBoundingClientRect().left || b.getBoundingClientRect().right > modal.getBoundingClientRect().right).map((b) => b.textContent),
    };
  });
  expect(row.labels).toEqual(["Cancel", "Drop", "Answer, keep open", "Answer and close"]);
  expect(row.tips).toEqual(["Close without answering; the task keeps waiting", "Save the answer and drop the task", "Save the answer; the task stays open", "Save the answer and close the task as done"]);
  await expect(dialog).toBeVisible();
  await shot(page, info, "answer-row");
  expect(row.spill).toEqual([]);
  expect(new Set(row.widths).size).toBe(1);
  expect(new Set(row.tops).size).toBe(1);
  expect(row.right).toBeLessThanOrEqual(page.viewportSize()!.width);
  expect(row.outside).toEqual([]);
  await dialog.getByRole("button", { name: "Answer and close" }).click();

  await expect(dialog).toHaveCount(0);
  await expect(card).toHaveCount(0);
  await expectCounts(seeded);
  expect(cliCount(cs, "decision")).toBe(seeded);
  const shown = showTask(cs, id);
  expect(shown.labels).not.toContain("needs-owner");
  expect(shown.status).toBe("done");
});

test("the waiting inbox opens in the light and the dark theme without a problem", async ({}, info) => {
  await page.goto(url("/tasks?project=DM"));
  await expect(island()).toBeVisible();
  await shotThemes(page, info, "waiting");
  expectNoProblems();
});

test("the Answer dialog fits a 600 px window: every button inside the dialog, the dialog inside the window, no label spilling", async () => {
  const was = page.viewportSize()!;
  await page.setViewportSize({ width: 600, height: 800 });
  try {
    await page.goto(url("/tasks?project=DM"));
    await island().getByRole("button", { name: "Answer" }).first().click();
    const dialog = page.getByRole("dialog");
    await expect(dialog).toBeVisible();
    const fit = await dialog.evaluate((d) => {
      const modal = d.closest(".ah-dialog")!;
      const m = modal.getBoundingClientRect();
      const buttons = [...modal.querySelectorAll<HTMLElement>(".ah-dialog__footer button")];
      return {
        modal: [Math.round(m.left), Math.round(m.right)],
        outside: buttons
          .filter((b) => {
            const r = b.getBoundingClientRect();
            return r.left < m.left - 0.5 || r.right > m.right + 0.5 || r.bottom > m.bottom + 0.5;
          })
          .map((b) => b.textContent),
        spill: buttons
          .filter((b) => {
            const l = b.querySelector(".ah-btn__label");
            return !!l && (l.scrollWidth > l.clientWidth + 0.5 || l.getClientRects().length > 1);
          })
          .map((b) => b.textContent),
      };
    });
    // a 1rem margin on each side, as every dialog keeps (the row wraps rather than widening the dialog past it)
    expect(fit.modal[0]).toBeGreaterThanOrEqual(16);
    expect(fit.modal[1]).toBeLessThanOrEqual(584);
    expect(fit.outside).toEqual([]);
    expect(fit.spill).toEqual([]);
    await dialog.getByRole("button", { name: /^Cancel/ }).click();
  } finally {
    await page.setViewportSize(was);
  }
});

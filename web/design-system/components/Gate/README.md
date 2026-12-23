# Gate

A page outside the shell: one centred island on the window ground, for the pages a visitor sees before there is a session (sign-in, enrolment).

**You provide:** `title` (the one line under the product name), the body as children (an `InlineStatus`, then the actions in `div.ah-gate__actions`), optional `host` (the address the page is open on), `banner`, `footer`, `product` (default "Agents Hub"), `width` (default 400).

- No `ToolStripe`, toolbar or `StatusBar`: nothing in them works before sign-in, so nothing is drawn. The island is 400px wide, `bg-island`, `radius-xl`, centred both ways on `bg-window`. It does not grow with the window: the same box at 1100, 1920 and 2560.
- Box math: 24px padding, 16px between parts. The head is 22px: the product name in 16 / 22 semibold, the host in 11px mono `text-secondary` at the right. Then the title in 12px `text-secondary`, one line that says what the page does ("Sign in with your passkey"). Then the content. No user name, no password, no "remember me", no marketing.
- One primary button, first in `.ah-gate__actions`, with `data-autofocus`. While a step waits on Windows Hello the primary is disabled and a Cancel (`Esc`) stands next to it.
- Where the step stands is one `InlineStatus` above the actions: waiting (`busy`, info), cancelled (neutral, "Nothing changed", the button is back), failed (error, says what to do). A cancel is never shown as an error.
- A condition that blocks the page (the hub does not answer) is a `Banner` in `banner`, across the top of the island, with Retry; the primary stays disabled while it holds.
- What a step binds to is a `dl.ah-gate__facts`: label in `text-secondary`, value in `text`, mono for a hostname, a PC name, a countdown. A command to type is a `CodeBlock` with copy.
- `footer` is the recovery path in one sentence ("In an elevated terminal on this PC run `aghub site enroll`"), shown when it helps: after a failure, not before.
- After sign-in the page goes back to the page that asked for it: `next`, an internal path only ("Signed in. Back to /facts/F-311..."); anything else, or nothing, goes to Tasks.
- A one-time link that runs out while Windows Hello is open expires the request with it: the page shows the expired state and ignores a late answer.
- The island lands on whole pixels: when centring leaves half a pixel, it moves down by one.

Markup: `main.ah-gate > section.ah-gate__island[aria-labelledby] > div.ah-gate__banner + div.ah-gate__body > header.ah-gate__head > span.ah-gate__product + span.ah-gate__host.ah-mono; h1.ah-gate__title; children` `+ footer.ah-gate__foot`.

# Tester passkey: a write session on the live site without the owner's passkey

`tester-passkey.ts` enrols a fresh passkey held only by a Chrome DevTools virtual authenticator in a Playwright Chromium, signs in to the live hub with it, runs the work, then removes that passkey from the hub in `finally`. The private key lives only in that browser process: nothing is written to disk but the ledger below.

Needs: an elevated terminal (it runs `aghub site enroll` itself; the link stays in memory and is never printed), the hub running, `pnpm install` done in `web/`.

```
cd web/apps/web
node e2e/live/tester-passkey.ts check                         # sign in, prove write rights on Settings > Passkeys, clean up
node e2e/live/tester-passkey.ts run <script.ts> [--headed]    # sign in, run your script on the signed-in page, clean up
node e2e/live/tester-passkey.ts cleanup                       # remove tester passkeys a killed run left (and its own)
```

Options: `--minutes N` (default 15) ends the work and cleans up; Ctrl+C does the same. Exit 0 done and cleaned up, 1 the work or the cleanup failed or something was kept (stderr says which), 2 did not run (bad arguments, no enrol link).

## A tester's script

```ts
// my-check.ts - default export, gets the signed-in Playwright page of the site
import type { TesterScript } from "<repo>/web/apps/web/e2e/live/tester-passkey.ts";
const run: TesterScript = async ({ page, origin, signal, log }) => {
  await page.goto(`${origin}/tasks?project=DM`);
  // ... clicks, fills, expect-style checks; throw to fail the run
  log("done");
};
export default run;
```

A throw (of anything, `undefined` included), a timeout or Ctrl+C still removes the passkey. On a timeout or Ctrl+C `signal` fires and the script's page is closed before the cleanup, so its next page call throws; pass `signal` to your own waits and fetches. The type import is optional; Node runs the script with type stripping, so keep to erasable TypeScript (no enums, no parameter properties) and import packages that `web/apps/web/node_modules` resolves by absolute path or not at all.

## For a browser agent (chrome-devtools MCP)

The chrome-devtools MCP cannot add a virtual authenticator, and its Chrome is another process, so it cannot borrow this session. A browser agent that needs a write writes its steps as a `run` script (Playwright locators: `getByRole`, `getByText`) and reads the tool's output; for screenshots it calls `page.screenshot({ path })` into its own scratch folder. For reads it opens the read-only link of `aghub site signin-link` in the MCP Chrome.

## What it guarantees

- Only passkeys this tool created are removed. The site stores no passkey name, so the ledger is the tester label: one file per run, `%LOCALAPPDATA%\AgentsHub\tester-passkeys\<pid>-<start ms>.json` (`AGHUB_TESTER_LEDGER` overrides the folder), holding the credential id and the hub's `createdAt` of that passkey, read from the hub right after the enrolment (no secret; deleted once the passkey is gone). A passkey is removed only when the hub lists it with that id and that exact `createdAt`; anything else (another `createdAt`, a file that does not parse or whose name does not match its content) is kept, printed as `kept ...`, and the run exits 1. A hub read error in the cleanup removes nothing. Every other passkey is checked to be still there at the end (`other passkeys kept N of N`).
- A ledger entry of another run is swept only once its process is gone or it is over 6 hours old. Concurrent runs never rewrite each other's files.
- The tool never signs out: a sign-out from a write session rotates the security stamp and ends every session (the owner's, read-only agents', other runs'). It only closes its browser.
- Residual: a forged ledger file with an owner passkey's exact id and `createdAt` would match; both are visible only to a write session (a read-only session lists no passkeys).
- A hard kill (no `finally`) leaves the passkey and its ledger entry; the next `check`, `run` or `cleanup` removes it. The key itself died with the browser, so the leftover entry cannot sign anyone in.
- The site keeps the last passkey of a host name; the tool says so instead of trying.
- Output passes through a redactor (an `#token` or any 32+ character token run is masked); credential ids are printed as 8-character prefixes.
- Live writes in a `run` script are real: keep them to what the check needs.

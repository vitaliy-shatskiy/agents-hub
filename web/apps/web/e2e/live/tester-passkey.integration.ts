// @vitest-environment node
// The tester passkey's Playwright adapter against a fake site in a real headless Chromium. Session and ledger unit
// tests: tester-passkey.unit.ts.
import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { describe, expect, it } from "vitest";
import { playwrightHub } from "./tester-passkey";

// A fake site: /enroll creates a resident credential for localhost in the virtual authenticator, then shows the hub's stripe.
const enrollPage = `<!doctype html><button id="r">Register passkey</button><div id="out"></div><script>
document.getElementById("r").onclick = async () => {
  await navigator.credentials.create({ publicKey: { rp: { id: "localhost", name: "fake" }, user: { id: new Uint8Array(16), name: "t", displayName: "t" },
    challenge: new Uint8Array(32), pubKeyCredParams: [{ type: "public-key", alg: -7 }], authenticatorSelection: { residentKey: "required", userVerification: "required" } } });
  document.getElementById("out").innerHTML = '<p>Passkey registered</p><button id="o">Open Agents Hub</button>';
  document.getElementById("o").onclick = () => document.body.insertAdjacentHTML("beforeend", '<nav class="ah-stripe" aria-label="Tool windows">x</nav>');
};</script>`;

async function withFakeSite(body: (origin: string, seen: string[]) => Promise<void>) {
  const seen: string[] = [];
  const server = createServer((req, res) => {
    seen.push(`${req.method} ${req.url}`);
    res.writeHead(200, { "Content-Type": req.method === "GET" ? "text/html" : "application/json" }).end(req.method === "GET" ? enrollPage : "{}");
  });
  await new Promise<void>((done) => server.listen(0, "127.0.0.1", done));
  try {
    await body(`http://localhost:${(server.address() as AddressInfo).port}`, seen);
  } finally {
    await new Promise((done) => server.close(done));
  }
}

describe("the Playwright adapter against a fake site", () => {
  it("close() sends no sign-out: the owner's sessions and the security stamp are left alone", async () => {
    await withFakeSite(async (origin, seen) => {
      const hub = await playwrightHub(false, () => Promise.resolve({ origin, token: "fake-token-0123456789" }));
      try {
        expect(await hub.enrol()).toMatch(/^[A-Za-z0-9_-]{16,}$/);
      } finally {
        await hub.close();
      }
      expect(seen).toContain("GET /enroll");
      expect(seen.filter((s) => s.includes("/auth/signout"))).toEqual([]);
    });
  });

  it("abort() closes the script's page and carries the credential to a fresh one", async () => {
    await withFakeSite(async (origin) => {
      const hub = await playwrightHub(false, () => Promise.resolve({ origin, token: "fake-token-0123456789" }));
      try {
        const id = await hub.enrol();
        const scriptPage = hub.page;
        await hub.abort();
        expect(scriptPage.isClosed()).toBe(true);
        expect(hub.page.isClosed()).toBe(false);
        expect(await hub.created()).toBe(id);
      } finally {
        await hub.close();
      }
    });
  });
});

# README pictures

Every picture is drawn by a script from a throwaway hub with an invented web shop, in a light and a dark version. Redraw them after a change of the screens they show:

```powershell
dotnet build AgentsHub.slnx
pnpm --dir web build
node docs/media/capture.mjs
```

- Run it in an elevated terminal: `aghub atlas push` and `aghub site enroll` are for the owner only.
- It needs the Chromium of the browser tests and `ffmpeg` on `PATH`.
- It creates `C:\src\demo-shop` and deletes it at the end. If the folder exists, the script stops and changes nothing.
- The hub has its own pipe, port and temporary data directory; an installed hub is not touched.
- `node docs/media/capture.mjs <checkout>` uses the build of another checkout.

| File | What it does |
|---|---|
| `capture.mjs` | takes the screenshots and frames them |
| `demo-hub.mjs` | starts, fills and stops the hub |
| `demo-shop.mjs` | the shop: source files, tasks, links, facts |

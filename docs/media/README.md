# README pictures

Every picture is made by a script. Make one again after a change of what it shows:

```powershell
node docs/media/draw.mjs           # hero, diagram, feature icons, ../social-preview.png

dotnet build AgentsHub.slnx
pnpm --dir web build
node docs/media/capture.mjs        # the Graph and Atlas pictures
node docs/media/record-demo.mjs    # demo.gif and demo.mp4
```

The drawings take their colours, fonts and corners from `web/design-system/tokens.css`. The screens come from a throwaway hub with an invented web shop. For those two scripts:

- Run them in an elevated terminal: `aghub atlas push` and `aghub site enroll` are for the owner only.
- They need the Chromium of the browser tests and `ffmpeg` on `PATH`.
- They create `C:\src\demo-shop` and delete it at the end. If the folder exists, they stop and change nothing.
- The hub has its own pipe, port and temporary data directory; an installed hub is not touched.
- `<checkout>` as an argument uses the build of another checkout.

| File | What it does |
|---|---|
| `draw.mjs` | draws the SVG files and the social preview |
| `capture.mjs` | takes the screenshots and frames them |
| `record-demo.mjs` | records a walk through the site while `aghub` calls change it, and encodes it |
| `demo-hub.mjs` | starts, fills and stops the hub |
| `demo-shop.mjs` | the shop: source files, tasks, links, facts |

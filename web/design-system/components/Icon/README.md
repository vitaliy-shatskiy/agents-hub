# Icon

An icon from JetBrains' own open icon set (`@jetbrains/icons`, Apache-2.0), in the set's native 12, 16 and 20px drawings, colored with `currentColor`.

**You provide:** `name` (one of the bundled names, `Icon.names` lists them), `size` (`12`, `16` default, `20`) and `label` when the icon stands alone and carries meaning.

- Each size is its own drawing on its own pixel grid, not a scaled copy. Pick the size, never scale with CSS. `Icon.sizes(name)` tells which drawings exist; three icons (`play`, `fullscreen`, `fullscreen-exit`) ship only at 16px and are scaled when asked for another size, so avoid them at 12 and 20.
- Which size goes where: 16px in rows, buttons, inputs, menus, tabs, trees, headers and diagram nodes (a 16px icon next to 12/16 text: the same 16px box). 12px next to 11/14 text and in tight spots: 20px chips, 16px badges, the status bar, breadcrumbs, sort arrows and tab close. 20px in the tool stripe, the bottom tab bar, touch rows and buttons, and empty states.
- An icon is always vertically centered in its box with whole-pixel margins: 4 + 16 + 4 in a 24px row, 6 + 16 + 6 in a 28px control, 4 + 12 + 4 in a chip, 5 + 20 + 5 in a stripe button.
- Icons inherit color: `icon` by default, `icon-muted` for chevrons and close glyphs, a tone color only for status. Do not recolor parts or mix in another set.
- Without `label` the icon is hidden from assistive tech; the text next to it does the talking. An icon-only control gets its name from the control (`Button` `label`).
- Fixed meanings: `success` passed, `warning` warning, `exception` error, `info-filled` info, `run` running, `time` waiting, `hourglass` queued, `remove` skipped, `stop` stop, `pause` pause, `lock` blocked, `eye` watch, `user-hourglass` waiting for owner, `calendar` deferred, `ok` done, `briefcase` work organisation, `leaf` Eco mode, `permission` a passkey, `arrow-up-right` opens in place (`OpenButton`: a row, a card, a node), `new-window` opens somewhere else (a tab, the editor). Do not reuse these for anything else.
- Need a glyph that is not bundled: take it from `@jetbrains/icons` by name and add it to the bundle build. Do not draw one. The three exceptions are `briefcase`, the Work marker, `leaf`, Eco mode, and `arrow-up-right`, the Open button: the set has none of them, so they were drawn for this system on the set's grid (1, 1.25 and 1.5px strokes at 12, 16 and 20px).

Markup: `svg.ah-icon[width][height][viewBox="0 0 N N"]` where N is the native size, with the set's paths inside.

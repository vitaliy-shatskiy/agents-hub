# ModeItem

An active machine mode in the toolbar: its glyph and when it ends ("Eco until 00:00"), the countdown in the tooltip, the details in a popover.

**You provide:** `icon`, `label` ("Eco until 00:00"), `title` ("Eco mode", the popover title), `countdown` (the tooltip: "Eco ends at 00:00, in 13 h 48 min"), the popover body as children; optional `tone` (`info` by default), `open` / `onOpenChange`, `width` (300 by default).

- A `Chip` that is a button, in the mode's tone, with a 12px glyph; first in the right-hand group of the toolbar, before the hub status. It is colored because a mode that is on is a state the owner should notice. With no mode on nothing is drawn: quiet when healthy.
- Read-only: modes are switched outside the site. The popover says what the mode restricts in one line ("No local models, no benchmarks."), when it ends (`07.10.2026 00:00` in mono, "in 13 h 48 min"), when it started, and "Switched outside the site - end it where it was started." No toggle, no "End now".
- The countdown is in minutes and changes once a minute; nothing ticks by the second. The accessible name carries it: "Eco until 00:00, Eco ends at 00:00, in 13 h 48 min".
- Several modes at once: one item per mode, in a fixed order. With more than two, one item "N modes" whose popover lists them, each with its restriction and end.
- Eco's glyph is `leaf`: the JetBrains set has none, so it is drawn on the set's grid, like `briefcase`.

Markup: `span.ah-popover-anchor.ah-popover-anchor--end > span.ah-tip > button.ah-chip.ah-chip--btn.ah-mode.ah-chip--{tone}[aria-haspopup=dialog][aria-expanded] > svg.ah-icon + span` `+ div.ah-popover`.

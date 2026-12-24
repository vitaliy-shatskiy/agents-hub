# Tooltip

A small label that appears on hover or focus to name a control and show its shortcut.

**You provide:** `content` (a few words), optional `kbd`, `placement` (`top` default, `bottom`), `align` (`start` default, `end`), and exactly one focusable child.

- Measured from Rider's tooltip: `bg-tooltip` (one step lighter than the window in dark; a light surface in light, because the system has no inverted blocks), `radius-md`, `shadow-toast` over a 1px `border-menu` edge, padding 7px `space-12`, text `body` in `text-on-tooltip`. 30px tall = 7 + 16 + 7.
- Shows after 400ms on hover and immediately on keyboard focus; hides on leave, blur or `Esc`. It is linked to the child with `aria-describedby`.
- Content is the control's name, sentence case, no period: "Hide tool window". Put the shortcut in `kbd`, not in the text.
- Required on every icon-only button (the `Button` `label` gives the name; the tooltip shows it). Use it on a disabled control to say why it is disabled.
- Never put actions, links or essential information in a tooltip: it is unreachable on touch. Anything the user must read goes in the UI.
- One line, 40 characters at most. If it needs more, it is a `Banner` or an inspector section.
- The tooltip is positioned with CSS relative to its wrapper and does not flip; choose `placement` and `align` so it stays in view (use `bottom` in headers, `end` at the right edge).
- Not rendered on the phone.
- For a title on any element, and for text cut by an ellipsis, use the page's `TooltipLayer`; `Tooltip` stays for a tooltip with a key cap or one that is open in a still frame.

Markup: `span.ah-tip(.ah-tip--bottom)(.ah-tip--end)(.ah-tip--open) > {child}[aria-describedby] + span.ah-tooltip[role=tooltip] > span + kbd.ah-kbd`.

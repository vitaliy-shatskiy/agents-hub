# InlineStatus

One line that says where a step stands, next to the control that started it: waiting for Windows Hello, cancelled, not accepted, done.

**You provide:** the text as children, `tone` (`neutral` by default, `info`, `success`, `warning`, `error`), `busy` for a step that waits on something outside the page, optional `icon` (or `false`) and `id` (point the control's `aria-describedby` at it).

- 12 / 16 text with a 16px icon in front, wrapping under itself; no fill, no border. Neutral text is `text-secondary` with an `icon-muted` glyph; info is `text` with an `info` glyph; success, warning and error take `success-text`, `warning` and `error-text`. The glyph and the words carry the meaning, never the color alone.
- Default glyphs: `spinner-static` when `busy` (it does not turn: no animation over 120 ms), `unrelated` neutral, `info`, `success`, `warning`, `exception`.
- Use it for the result of the owner's own action, where the action is: the footer of a `Dialog` (`footerStart`), the actions of a `Gate`, the toolbar of a page, the foot of a `FieldSlot`. A condition of a pane is a `Banner`; an event in the background is a `Toast`.
- Say what happened and what to do: "Confirm in Windows Hello...", "Cancelled. Nothing changed.", "Passkey not accepted. Try again." A cancel is `neutral`, never an error.
- `error` is `role="alert"` (assertive); the others are `role="status"` (polite), so a screen reader hears the change without a focus move. One line per control: replace it, never stack them.

Markup: `p.ah-istatus.ah-istatus--{tone}[role][aria-live][aria-busy] > svg.ah-icon + span`.

# Chip

A 20px label for the state or kind of a record: status chips pair a tinted fill with an icon and a word, tag chips are outlined mono capitals.

**You provide:** `tone` (`neutral`, `info`, `success`, `warning`, `error`), an optional `icon` and the label as children. `variant="tag"` renders the outlined tag instead. With `onClick` the chip is a button (`pressed` for a toggle); `size="touch"` is its phone size.

- Colors are Rider's. Box math: 20px = 3 + 14px line + 3 = 4 + 12px icon + 4; label in `small` (11px); inset `space-6`; `radius-sm`.
- A status chip always has an icon and a word. Never rely on the tint: two states that share a tone must differ by icon.
- For task state, priority and freshness use `TaskStatus`, `Priority` and `Freshness`: their color, icon and word are fixed there. `Chip` is for everything else.
- Run state mapping: queued `neutral` + `hourglass`, running `info` + `run`, waiting `warning` + `time`, passed `success` + `success`, failed `error` + `exception`, skipped `neutral` + `remove`. Keep one mapping across the whole app.
- Labels are lowercase, one to three words: "waiting for review".
- Tag chips are for a fixed vocabulary (fix, feature, chore): `data-caption`, uppercase, `border` outline, `text-secondary`. Not for free text.
- A status chip in a cell or a row is plain text, not a control. A chip becomes a control only with `onClick` (a filter chip in a toolbar, see below); a toggle in a button row stays a ghost `Button` with `aria-pressed`.
- One status chip per cell. Inline in a text line a chip aligns to the top of the line box, so it always lands on a whole pixel; in a row, center it with flex.

- Phone: a filter chip is `size="touch"`: a 36px pill with 16px text, a 16px icon and a 44px tall tap area. Chips sit in one row that scrolls sideways (`.ah-chips--scroll`), never wrapped; the pressed one takes the `info` tone, and each says what it would leave ("Mismatches 1"). Chips that only annotate a row stay 11px.

Markup: `span|button.ah-chip(.ah-chip--btn)(.ah-chip--touch)(.ah-chip--info|--success|--warning|--error)[aria-pressed] > svg.ah-icon + span`; `span.ah-tag`.

A chip that acts is a button: give it `onClick` (a filter chip opens its editor, a label chip filters by that label). It keeps the chip box, shows a `border-contrast` ring on hover and takes keyboard focus; `pressed` sets `aria-pressed`. A chip without `onClick` is plain text. Markup: `button.ah-chip.ah-chip--btn`.

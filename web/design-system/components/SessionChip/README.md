# SessionChip

An agent session without an avatar: a state dot and the short session id in mono, 20px tall.

**You provide:** `id` (the short id, "s-7f3a"), `state` (`active`, `idle`, `waiting`, `error`, `offline`), `showState` to print the state word after the id, and `onClick` to make it a button.

- The dot differs by shape as well as color, so it survives color blindness and a glance at 8px: `active` filled green circle, `idle` hollow ring, `waiting` half-filled amber circle, `error` red diamond, `offline` grey dash.
- The state is always in the accessible name and tooltip ("Session s-7f3a, waiting"). Where there is room (inspector, tree `end`), set `showState` so the word is visible too. In a dense table column the dot plus the column header is enough.
- Box math: 20px = 1 + 2 + 14px line + 2 + 1 = 1 + 5 + 8px dot + 5 + 1; dot to id `space-6`.
- The id is `data-small` mono, never truncated. Use the same short id everywhere the session appears.
- As a button it opens the session; hover is `bg-hover`.
- No avatars, initials or agent logos anywhere in the product: the id is the identity.
- A product addition; the outlined shape follows the tag chip.

Markup: `span|button.ah-session.ah-session--{state} > span.ah-session__dot + span + span.ah-session__state`.

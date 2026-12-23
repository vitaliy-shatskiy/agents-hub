# Banner

A full-width strip at the top of an island that states a condition of that island and stays until the condition ends.

**You provide:** `tone` (`info`, `success`, `warning`, `error`), an optional `title`, the message as children, `actions` (`{ label, onClick, locked?, onLockedClick? }`) and `onClose` when it may be dismissed. `window` for a condition of the whole window.

- Use for a persistent state of the pane: "Agent host is offline", "Showing cached data from 14:02", "3 tasks are blocked by this one". A one-time event is a `Toast`; a field problem is an `Input` message.
- Measured from DataGrip's editor banner: a solid tinted fill edge to edge (`info-fill`, `success-fill`, `warning-fill`, `error-fill`), no border, no radius, text in `text`. Min height 32px = 8 + 16px text + 8; left inset `space-12`.
- The fill alone is not the signal: the banner always starts with a 16px tone icon (`info-filled`, `success`, `warning`, `exception`) in `text`, and the first words name the condition.
- One sentence, then up to two text actions on the right. Actions are `text` with an underline, because `text-link` does not reach 4.5:1 on the fills.
- `error` is `role="alert"`; the others are `role="status"`.
- Place it directly under the island header, above the content, never floating. At most one banner per island; if two conditions hold, show the more severe one.
- Not dismissible while the condition blocks work (offline, read-only). Dismissible for advice.
- `window`: a condition of the whole window, not of one pane. The one such condition is an expired session: "Signed out - sign in to save changes" with "Sign in with passkey". It appears as soon as the hub answers that the session expired, on any request or on the live subscription, not only on Save. It stands in `div.ah-winbar` directly under the toolbar, from the stripe edge to the window edge, with `radius-xl` like an island, and pushes the islands down by its height; nothing else on the screen changes. The page under it keeps what is open, edits included. While Windows Hello asks, the same banner says so (info, "Confirm in Windows Hello...", Cancel); a refused passkey makes it an error with what to do. Sign-in succeeded: the banner goes and a `Toast` says what was saved.
- An action that writes, in a session that may not write (a read-only agent session): pass `locked` (the reason, a sentence). It keeps its place and reads as locked: `.ah-link--locked`, a 12px `lock` before the label, both in `text-secondary` (not `text-disabled`: that is 1.2:1 on a dark fill), no underline, `aria-disabled="true"`, the tooltip "Keep mine - Read-only session: an agent can look, not change.", the reason as `aria-description`; a click calls `onLockedClick` (the screen's info toast) and nothing else. Never hide it: the banner would change its meaning.
- Only `error-fill` was measured (DataGrip); the other three fills are built the same way from the status colors.

Markup: `div.ah-banner.ah-banner--{tone}(.ah-banner--window)[role] > span.ah-banner__icon + div.ah-banner__body > span.ah-banner__title` `+ div.ah-banner__actions > button.ah-link(.ah-link--locked)[aria-disabled]` `+ button.ah-btn--icon`.

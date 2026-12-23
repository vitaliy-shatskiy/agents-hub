# Toast

A short notice about something that happened in the background, with a tone icon, a title, one line of detail and up to two actions.

**You provide:** `tone` (`info`, `success`, `warning`, `error`), `title`, the detail as children, `actions` (`{ label, onClick, locked?, onLockedClick? }`) and `onClose`. Stack toasts in a `div.ah-toasts` container.

- Use for events the user did not just cause: a run finished, an agent is waiting, a device came back. The result of a click belongs inline; a condition that persists belongs in a `Banner`.
- Measured from Rider's notification balloon: 360px wide, `bg-toast` (one step lighter than the window), 1px `border-menu`, `radius-lg`, `shadow-toast`, `space-12` padding. The surface is the same for every tone: only the 16px icon is colored, and the title says the outcome in words ("Run failed").
- Title in semibold, then one sentence with the id and the number that matters. Ids stay readable; do not truncate them.
- The first action is a small outlined button, the second a text link. A `locked` action keeps its place: the button as `Button locked`, the link as `.ah-link--locked` (see `Banner`). On `bg-toast` links are `text` with an underline, because `text-link` is under 4.5:1 there.
- `error` is announced as `role="alert"` and stays until dismissed. Other tones are `role="status"`; the app may remove them after 8 seconds unless hovered or focused. The component has no timer.
- Position: bottom right above the status bar on desktop, full width above the `BottomTabBar` on the phone. At most three visible; older ones go to the inbox.

Markup: `div.ah-toast.ah-toast--{tone} > span.ah-toast__icon + div.ah-toast__body > .ah-toast__title + .ah-toast__text + .ah-toast__actions > button.ah-btn.ah-btn--sm + button.ah-link` `+ button.ah-btn.ah-btn--ghost.ah-btn--icon.ah-btn--sm`.

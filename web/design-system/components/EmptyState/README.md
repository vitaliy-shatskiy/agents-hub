# EmptyState

What an island shows when it has nothing to list: one icon, a title, a sentence, an action and the keys that help.

**You provide:** `icon`, `title`, the explanation as children, `actions` (one or two buttons) and `hints` (`[{ keys, label }]`).

- Centered in the island body: a native 20px icon in `icon-muted`, the title in `heading`, the text in `body` `text-secondary` (max 320px wide), then actions and a `ShortcutHints` row, all `space-8` apart.
- Centering is corrected to whole pixels: when the free space is odd the block shifts by 1px, so text and icons never sit on half a pixel.
- Say what the pane is for and what to do next: "No tasks yet" / "Create a task or import them from a repository." Not "Nothing here".
- Three cases, three wordings: first run (teach, primary action), filter with no results (name the filter, offer "Clear filter"), nothing selected in an inspector (one line, no action).
- One primary action at most; the rest as hints with keys. An empty state is where the keyboard path is taught.
- No illustrations, mascots or large icons.
- Errors are not empty states: a failed load is a `Banner` with "Retry".
- No Rider source in the screenshots; an addition drawn with the same tokens.

Markup: `div.ah-emptystate > div.ah-emptystate__body > svg.ah-emptystate__icon + h3.ah-emptystate__title + p.ah-emptystate__text + div.ah-emptystate__actions + div.ah-hints`.

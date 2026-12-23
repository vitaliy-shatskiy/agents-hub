# Skeleton

Grey placeholder bars in the shape of the content that is loading, on the same row grid as the real thing.

**You provide:** `variant` (`table`, `tree`, `text`, `block`), `rows`, and for `block` a `width` and `height`. `label` names what is loading for assistive tech.

- Rows match the real components exactly: `table` rows are 28px, `tree` rows 24px with a 16px box where the node icon sits and `space-8` indent steps, `text` rows 20px (the `prose` line). When data arrives nothing shifts.
- Bars are 8px high in `bg-scrollbar` with `radius-xs`; widths vary from a fixed list so the pattern looks like data and does not jitter between renders.
- Show it only when loading takes longer than about 300ms; shorter waits show nothing. After 10 seconds replace it with a `Banner` or `EmptyState` that explains.
- The pulse is a slow opacity change and stops under reduced motion.
- Keep the real header (island title, table header) visible above the skeleton; only the rows are placeholders.
- Never put a spinner on top of a skeleton, and never use a skeleton for an action in progress: that is a `ProgressBar`.
- The root is `role="status"` with `aria-busy`.
- No Rider source (Rider shows "Loading..." text); an addition drawn with the same tokens.

Markup: `div.ah-skeleton.ah-skeleton--{variant}[role=status][aria-busy] > div.ah-skeleton__row > span.ah-skeleton__box + span.ah-skeleton__bar`.

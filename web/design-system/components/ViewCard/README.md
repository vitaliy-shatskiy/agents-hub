# ViewCard

One view on the home grid of the Atlas: its name, the question it answers, its size and when it was generated.

**You provide:** `id`, `title`, `icon`, `question`, `counts`, `generated` (`DD.MM.YYYY HH:mm`), `stale` (the reason, when a source changed after the view was generated), `kbd` (the jump keys), `selected`, `onSelect`, `onOpen`, and children for one extra line (project badges).

- A card follows the click rule of every list: hover highlights, the first click selects (the inspector then says what the view answers, when it was generated and from what), a click on the selected card or `Enter` opens the view. The whole card is the target; the title is the button.
- Box: `bg-raised` with a 1px `border-subtle` outline, `radius-md`, padding 8 / 12 / 10. The title is 12px semibold after a 16px icon; the question is `text-secondary`, two lines at most, and the box always keeps two lines so the cards of a row have one height; the counts are mono 11px in `text`; "generated" and its date sit at the right in 11px.
- `stale` adds the `Freshness` "check" chip after the counts, with the reason as its tooltip. It is amber, not red: the view still shows, one of its sources moved since.
- `kbd` shows the two-key jump (`G` `L`) in the top right corner.
- Selected is `selection-inactive`; while keyboard focus is in the grid it is `selection` with a 1px `accent` outline. `active={false}` keeps the inactive look.
- Grid: `repeat(auto-fill, minmax(288px, 1fr))` with an 8px gap, capped at 1672px: four cards in a row on a 1920px screen, five at 2560px.
- A view that is not built yet is a card like the rest; opening it says so in its tab.

Markup: `article.ah-vcard(.ah-vcard--selected)(.ah-vcard--active)[data-view][aria-current] > button.ah-vcard__title > svg + span`, `span.ah-vcard__kbd > kbd`, `p.ah-vcard__q`, `div.ah-vcard__extra`, `div.ah-vcard__meta > span.ah-mono + span.ah-chip + span.ah-vcard__gen`.

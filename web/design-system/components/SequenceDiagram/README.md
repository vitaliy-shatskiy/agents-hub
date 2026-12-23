# SequenceDiagram

Who calls whom, in order: actors across the top, a lifeline under each, numbered messages between them.

**You provide:** `actors` (`{ id, label, subtitle?, icon?, category?, state? }`) and `messages` in order: steps (`{ id?, from, to, label, kind?, state?, mono?, tooltip?, selected?, dimmed? }`) and section titles (`{ section, note? }`), plus a `label`. For a long scenario: `limit`, `step` and `onMore`; to make steps pickable: `selectedId` / `onSelect(id)`.

- Actors are `DiagramNode`s in equal columns (at least 144px). The lifeline is a 1px `diagram-stroke` line from the actor down; a planned actor has a dashed border and a dashed lifeline.
- Each message is a 40px row: the label on a plate (an `EdgeLabel`) above a 1px line with an arrowhead. Messages are numbered automatically ("3. dispatch"), so the order survives being read aloud.
- Line and head: a call is a solid line with a filled head; `kind: 'reply'` has an open head; `state: 'planned'` is dashed. Direction comes from `from` and `to`.
- Selected message: 2px `diagram-stroke-selected`. Dim the others when one is selected.
- Labels are what is sent, in lowercase: "create task"; `mono` for routes and method names.
- A step between two actors spans the columns between them. A step inside one actor (`from` equal to `to`) is a small loop on the right of its lifeline with the label after it; a long label runs on to the right, over the lifelines it passes, and is cut with an ellipsis at the edge.
- Up to six actors. A long scenario is cut into sections: a `{ section, note? }` row is a title with a rule across all columns ("Send over the pipe", note "7 steps"). The numbering runs through the sections.
- `limit` caps the steps (the first 20 of 64). The row under the last step says "showing 20 of 64 steps" and, with `onMore`, offers "Show 20 more" (`step`, default the limit). A section title is drawn only together with its first step, so a capped view never ends on a title without a step, also when the cap falls exactly on a section border.
- Category swatches on actors need a `Legend`.
- Each message row has an accessible name: "Web UI to Dispatcher: create task".
- With `onSelect` every step is a button (`Enter` or `Space`), `selectedId` marks one, and the inspector shows where that step is in the code (file and line). Without it the rows are plain list items.
- A planned actor also carries the "planned" tag.

Markup: `div.ah-seq[role=group] > div.ah-seq__actor > div.ah-node` `+ div.ah-seq__lifeline(.ah-seq__lifeline--planned) + div.ah-seq__section[role=heading] > span.ah-seq__section-title + span.ah-seq__section-note` `+ div.ah-seq__msg(.ah-seq__msg--left|--self|--reply|--planned|--selected|--dimmed|--btn)[data-step] > div.ah-seq__label > span.ah-edge-label + div.ah-seq__line > span.ah-seq__head | span.ah-seq__self` `+ div.ah-seq__more > span + button`.

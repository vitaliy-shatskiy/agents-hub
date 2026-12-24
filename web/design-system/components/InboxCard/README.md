# InboxCard

One question an agent left for the owner: which task, how urgent, what is asked, who asked, and the button that answers it. The cards of the "Waiting for you" panel.

**You provide:** `code` (the task id), `project` (color slot), `work`, `priority`, `since` (when it was asked, `DD.MM.YYYY HH:mm`), `title` (the task title), `question` (the agent's question, one or two sentences), `askedBy` (an agent or worker name) with `askedIcon`, `session` (short id), `selected`, `active`, `onSelect()`, `onOpen()`, `onAnswer()`; `answerLocked` (the reason) with `onLockedClick` in a read-only session, which keeps Answer in place, locked.

- Put the cards in a `ToolWindow` titled "Waiting for you" with `icon="user-hourglass"`, `tone="warning"`, the `count` and `collapsible`. Most urgent first, then oldest first. With no questions collapse the island to its header with `summary="Nothing is waiting"`: one line, not an empty state.
- One name everywhere: the panel, the saved view and the chip in the inspector all say "Waiting for you". The status chip in a row keeps the vocabulary word, "waiting for owner".
- Rows of a card: the project badge with the id, the `Priority`, the Work marker, the date on the right (mono, `data-small`); the task title in `heading`; the question in `body`, wrapped, never truncated; the asker (icon and name, no avatar) with a `SessionChip`, and the Answer button on the right.
- Hover highlights the card (`bg-hover`) and never selects it. The first click selects the task (the inspector follows); a click on the selected card opens the task card. The title is the card's button and covers the whole card, so the keyboard reaches it with one tab stop and `Enter`.
- Answer is a small default `Button`, never primary: several cards are visible at once. It opens the note field of that task. On the selected card it shows its key (`answerKbd`).
- One pane shows the selection at a time. When the task was selected here, pass `active`: the card is drawn in `selection`, the list clears its own selection and the inspector says where its content came from ("from Waiting for you"). When the task was selected in the list, do not mark the card at all.
- Selected card: `selection-inactive`, or `selection` while focus is inside it or `active` is set; outlined chips switch to `text` on `border-contrast`.
- Box math: padding 8 / 12 / 10, rows 4px apart, a 20px meta row, 16px text lines, a 24px foot row; `border-subtle` hairline under each card.
- Phone: the same card at 16px text with a 44px Answer button; the panel is the first screen.
- The title shows two lines and the question three, cut with an ellipsis; the whole text is the tooltip (`TooltipLayer`). The card never shows the task's description.

Markup: `article.ah-inbox(.ah-inbox--selected)[aria-current] > div.ah-inbox__meta > span.ah-project, span.ah-priority, span.ah-inbox__since`; `h3.ah-inbox__head > button.ah-inbox__title`; `p.ah-inbox__question`; `div.ah-inbox__foot > span.ah-inbox__by, span.ah-session, button.ah-btn.ah-btn--sm.ah-inbox__answer`.

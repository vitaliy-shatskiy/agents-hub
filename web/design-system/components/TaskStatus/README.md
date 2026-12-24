# TaskStatus

The fixed vocabularies of a task: status, priority and freshness. Each value is a color, an icon and a word, and all three always appear together.

**You provide:** `TaskStatus` takes `status`, plus `until` (the date of a deferred task) and `title` (one line shown on hover: why a task is blocked); `Priority` takes `level` (0 to 4); `Freshness` takes `state` and optionally the age as children ("38 min"), `title` for the reason on hover, and `quiet` for a table column.

| `status` | word | icon | color token |
|---|---|---|---|
| `open` | open | `unrelated` | `task-open` |
| `in-progress` | in progress | `spinner-static` | `task-progress` |
| `blocked` | blocked | `lock` | `task-blocked` |
| `waiting` | waiting for owner | `user-hourglass` | `task-waiting` |
| `deferred` | deferred to 12.10.2026 | `calendar` | `task-deferred` |
| `watch` | watch | `eye` | `task-watch` |
| `done` | done | `ok` | `task-done` |
| `dropped` | dropped | `close` | `task-dropped` |

| `level` | text | icon | color token |
|---|---|---|---|
| 0 | P0 | `arrow-up` | `priority-p0` |
| 1 | P1 | `chevron-up` | `priority-p1` |
| 2 | P2 | `remove` | `priority-p2` |
| 3 | P3 | `chevron-down` | `priority-p3` |
| 4 | P4 | `arrow-down` | `priority-p4` |

| `state` | word | icon | color token |
|---|---|---|---|
| `fresh` | fresh | `checkmark` | `freshness-fresh` |
| `check` | check | `time` | `freshness-check` (amber) |
| `stale` | stale | `overtime` | `freshness-stale` |
| `retired` | retired | `remove` | `bg-hover`, `text-secondary` |

- Status and freshness are 20px chips with a tinted fill (`*-bg`), a 12px icon and the word. `dropped` is also struck through and outlined, so it differs from `open` without color.
- `deferred` always prints its date ("deferred to 12.10.2026", `until`); it is quieter than `open`: `text-secondary` on `bg-hover`. `blocked` is derived from links, never set by hand: put the reason in `title` ("blocked by DM-139 (open)").
- In a table column set `compact`: `waiting for owner` prints "waiting" and a deferred task prints "deferred 12.10" (day and month), or "deferred 15.01.27" when the year is not the current one (two digits: the only place a date is shortened). The full wording moves to the tooltip, so the column is as wide as its longest short word. Everywhere else (card, inspector, links) the full wording stays.
- With `onChange` a status or a priority is its own selector: a button with a 12px chevron that opens its menu (`S` and `P` on a task card). The status menu lists all eight values with their icons, the current one highlighted and checked; `blocked` is in the list, disabled, with "from links" where the shortcut would be, because it is derived and never set by hand. The priority menu is P0 to P4 with "most urgent" and "least urgent" at the ends. `open` / `onOpenChange` control the menu; arrows move, `Enter` picks, `Esc` closes and returns focus to the chip. A task that is blocked gets no `onChange`: its chip is not a button.
- `onClick` without `onChange` only draws the chevron button and leaves the menu to you.
- Priority is an outlined 20px mono label. The glyphs form an ordered set (arrow up, chevron up, dash, chevron down, arrow down), so the order reads without color.
- Do not rename the words, swap the icons or add a ninth status. If a new state appears, add it here first.
- One status chip per row, in its own column; priority in a narrow column before it; freshness next to the timestamp it describes, with the age: "check, 38 min".
- On a selected row the outlined ones (priority, dropped) switch to `text` on `border-contrast`, and `deferred` switches to `text`.
- Sources: the hues are Rider's (blue, green, yellow, red and the purple of its branch tag icon; each token's description gives the exact origin). The status set is the product's own, not a Rider element.

- A fact has three states. `fresh`: its source has not changed since it was verified. Stale (a cited source changed since `verified_at`): shown with the amber `check` chip, because "check" is the word the agents read next to that fact in their capsule; the reason is the tooltip. The generated file carries no mark: in the shadow phase it is byte for byte the source card. `retired` (`valid_to` is set): a neutral chip. The red `stale` chip is not a fact state; keep it for a cache or an index that is out of date.
- "Needs check" is a filter and a reason, not a fourth state, and never an age. A fact needs a check when its registered check failed, when that check last ran longer ago than its own interval, or when the fact was never verified since import. A fact without a check goes stale only when a cited source changes. Show it as a neutral chip with the `time` icon and the reason as the tooltip ("Check sdk-pin last ran 30.09.2026 12:44, longer ago than its interval of 3 d").
- `quiet` drops the fill and prints the word in `text-secondary` with the icon in its color: use it for `fresh` in a table, so a healthy column stays dim and only what needs the owner has a fill.

Markup: `span.ah-chip.ah-chip--task-{status} > svg + span`; `span.ah-priority.ah-priority--p{n} > svg`; `span.ah-chip.ah-chip--fresh-{state} > svg + span`.

# Input

A 28px text field with an optional leading icon, shortcut cap, label and message; `Select`, `Checkbox` and `Radio` share its field layout.

**You provide:** standard input props (`value`, `onChange`, `placeholder`...), plus `label`, `icon`, `kbd`, `hint`, `invalid` with `message`, `mono`, `size="touch"`. `Select` takes `label` and `options`; `Checkbox` and `Radio` take `label`, `hint` and the usual checked props (`name` groups radios).

- Box math: 28px = 1 + 5 + 16px text + 5 + 1; inset `space-8`; leading icon 16px with `space-6` to the text. Label above with `space-4`.
- The field is a 1px `border` outline on `bg-island` with `radius-sm`; `Select` is filled `bg-raised` like Rider's combo box. Because `border` is under 3:1, every field has a visible label or a leading icon: an empty unlabeled box is not allowed.
- Focus replaces the outline with a 2px `focus-ring`.
- Invalid: `error` outline, plus a message with a 12px `exception` icon in `error-text` under the field that says how to fix it ("Enter a number from 1 to 8"). The red outline never appears alone.
- `mono` for ids, branches, paths, numbers and anything pasted into a terminal.
- Placeholder is an example or a verb phrase in `text-muted`, never the only label.
- A filter field at the top of a tool window gets `icon="search"` and `kbd="/"`.
- Checkbox and radio: a 16px box (`radius-xs`) or circle on a 24px row, `accent` when checked with a 12px checkmark or a 6px dot, label to the right, optional `hint` under it. The whole row is the click target.
- Phone: `size="touch"` makes the field 48px tall and the text 16px so iOS does not zoom on focus.

Markup: `div.ah-field > label.ah-field__label + div.ah-input(.ah-input--invalid|--mono|--touch|--disabled) > svg + input.ah-input__el + kbd` `+ div.ah-field__msg(.ah-field__msg--error)`; `div.ah-select > select.ah-select__el + svg`; `label.ah-check(.ah-check--radio) > input.ah-check__el + span.ah-check__box + span.ah-check__text > span.ah-check__hint`.

`Textarea` is the multi-line member of the family: same label, hint and message, a 1px `border`, `radius-sm`, 5px / `space-8` padding, resizable downward only. Its text is `prose` (13/20) because it holds long-form text: a note, a description. Set `mono` when the field is Markdown source (13/22 mono). Markup: `div.ah-field > label.ah-field__label + textarea.ah-textarea(.ah-textarea--mono)(.ah-textarea--invalid)`.

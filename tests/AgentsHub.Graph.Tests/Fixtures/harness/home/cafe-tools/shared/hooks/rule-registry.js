// kettle-guard.js   DENIES the rows marked enforced below.
'use strict';
module.exports = [
  {
    id: 'no-decaf',
    enforced: true,
    tools: ['Bash'],
    source: 'rules/no-decaf.md, section 2',
    what: 'Never brew decaf.',
  },
  {
    id: 'cup-note',
    enforced: true,
    mainMode: 'note',
    source: '~/profile/rules/clean-cups.md',
    what: 'Remind to clean the cups.',
  },
  {
    id: 'grind-size',
    enforced: true,
    shadow: true,
    source: 'rules/no-decaf.md',
    what: 'Measured only.',
  },
  {
    id: 'smile',
    enforced: false,
    source: 'CLAUDE.md',
    what: 'Prose only.',
  },
  {
    id: 'queue-order',
    enforced: true,
    source: 'the barista handbook',
    what: 'A gate whose source names no file.',
  },
];

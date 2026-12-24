'use strict';
// Refuses an order while the kettle is cold.
const path = require('path');
const util = require('./lib/util');
const registry = require('./rule-registry.js');
const steam = path.join(__dirname, '..', 'steam.ps1');
// see https://example.com/docs/brew.js for the protocol
// a bare name in a comment states nothing: grind.js
const child = require('child_process');
child.execFileSync('pwsh', ['-File', steam]);
module.exports = { util, registry };

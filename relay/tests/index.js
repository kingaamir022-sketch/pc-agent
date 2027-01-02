// Entry point so `node --test relay/tests/` works on Node versions that
// treat a directory argument as a module path instead of scanning it.
// Importing each suite registers its tests with node:test. When the runner
// scans the directory instead, only *.test.js files match, so this file is
// not double-run.
import './commands.test.js';
import './login.test.js';
import './pairing.test.js';
import './remote-help.test.js';
import './security.test.js';
import './worker.test.js';
import './zero-cost.test.js';

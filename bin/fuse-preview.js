#!/usr/bin/env node
const run = require("../lib/run")

// Wait for fuse-preview to stop the proxy and its apps before returning to the shell.
// The Windows console already sends Ctrl+C to both processes.
run(process.argv.slice(2), { forwardSignals: true })
    .then(code => process.exit(code))

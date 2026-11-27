#!/usr/bin/env node
const run = require("../lib/run")

// Ctrl+C and kill signals are forwarded to fuse-preview, and the launcher waits for it to
// exit, so the proxy and any emulator it started are stopped rather than left running
// behind the prompt. A terminal's Ctrl+C reaches fuse-preview twice, which is harmless:
// its handler only sets a stop event.
run(process.argv.slice(2), { forwardSignals: true })
    .then(code => process.exit(code))

#!/usr/bin/env node
const path = require("path")
const run = require("dotnet-run")

// Ctrl+C reaches fuse-preview too, which stops the proxy and any emulator it
// started; wait for it to exit instead of leaving it running behind the prompt.
process.on("SIGINT", () => {})

run(path.join(__dirname, "fuse-preview.dll"),
    process.argv.slice(2))
    .then(process.exit)

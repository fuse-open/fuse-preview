const run = require("./lib/run")

// Runs fuse-preview with the given arguments; resolves to its exit code.
module.exports = function(args) {
    return run(args || [])
}

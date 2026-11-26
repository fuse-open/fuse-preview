const path = require("path")
const run = require("dotnet-run")

// Runs fuse-preview with the given arguments; resolves to its exit code.
module.exports = function(args) {
    return run(path.join(__dirname, "bin", "fuse-preview.dll"), args || [])
}
